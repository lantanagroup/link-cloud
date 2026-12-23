package com.lantanagroup.link.validation.configs;

import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.kafka.Topics;
import org.apache.kafka.clients.admin.Admin;
import org.apache.kafka.clients.admin.AdminClientConfig;
import org.apache.kafka.clients.admin.OffsetSpec;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.TopicPartition;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.boot.autoconfigure.ImportAutoConfiguration;
import org.springframework.boot.autoconfigure.kafka.KafkaAutoConfiguration;
import org.springframework.boot.test.context.SpringBootTest;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.kafka.annotation.EnableKafka;
import org.springframework.kafka.annotation.KafkaListener;
import org.springframework.kafka.config.ConcurrentKafkaListenerContainerFactory;
import org.springframework.kafka.config.KafkaListenerEndpointRegistry;
import org.springframework.kafka.core.ConsumerFactory;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.DefaultErrorHandler;
import org.springframework.kafka.listener.MessageListenerContainer;
import org.springframework.kafka.retrytopic.RetryTopicConfiguration;
import org.springframework.kafka.retrytopic.RetryTopicHeaders;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.kafka.test.context.EmbeddedKafka;
import org.springframework.test.annotation.DirtiesContext;
import org.springframework.test.context.TestPropertySource;

import java.math.BigInteger;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CopyOnWriteArrayList;
import java.util.stream.Collectors;
import java.util.stream.IntStream;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.fail;

/**
 * LEGLINK-1949: a {@code -Retry} record that is not due yet is held by the container and resubmitted later.
 * With more than one record per poll, that resubmission made spring-kafka forget the offsets of records still
 * in the async executor, so their acknowledgments were rejected and never committed. Runs the production retry
 * configuration from {@link KafkaConfig} against an embedded broker.
 * See Java/measureeval/docs/kafka-retry-architecture.txt, section 9.
 */
@SpringBootTest(classes = RetryTopicAsyncAckTest.TestConfig.class)
@DirtiesContext
@EmbeddedKafka(partitions = RetryTopicAsyncAckTest.PARTITIONS, topics = {Topics.READY_FOR_VALIDATION, Topics.READY_FOR_VALIDATION_RETRY})
@TestPropertySource(properties = {
        "spring.kafka.bootstrap-servers=${spring.embedded.kafka.brokers}",
        "spring.kafka.consumer.group-id=retry-async-ack-test",
        "spring.kafka.consumer.auto-offset-reset=earliest",
        "spring.kafka.producer.key-serializer=org.apache.kafka.common.serialization.StringSerializer",
        "spring.kafka.producer.value-serializer=org.apache.kafka.common.serialization.StringSerializer",
        "spring.kafka.consumer.key-deserializer=org.apache.kafka.common.serialization.StringDeserializer",
        "spring.kafka.consumer.value-deserializer=org.apache.kafka.common.serialization.StringDeserializer"
})
class RetryTopicAsyncAckTest {

    static final int PARTITIONS = 4;
    private static final String RETRY_TOPIC = Topics.READY_FOR_VALIDATION_RETRY;

    @EnableKafka
    @Configuration
    @ImportAutoConfiguration(KafkaAutoConfiguration.class)
    static class TestConfig {
        private final KafkaConfig production = new KafkaConfig();

        @Bean
        ConcurrentKafkaListenerContainerFactory<Object, Object> manualAckListenerContainerFactory(
                ConsumerFactory<Object, Object> consumerFactory) {
            return production.manualAckListenerContainerFactory(consumerFactory, new DefaultErrorHandler());
        }

        @Bean
        ConcurrentKafkaListenerContainerFactory<Object, Object> retryListenerContainerFactory(
                ConsumerFactory<Object, Object> consumerFactory) {
            return production.retryListenerContainerFactory(consumerFactory, new DefaultErrorHandler());
        }

        @Bean
        RetryTopicConfiguration retryTopics(
                KafkaTemplate<String, Object> template,
                @Qualifier("retryListenerContainerFactory")
                ConcurrentKafkaListenerContainerFactory<Object, Object> retryFactory) {
            return production.validationRetryTopics(template, retryFactory);
        }

        @Bean
        SlowConsumer slowConsumer() {
            return new SlowConsumer();
        }
    }

    /** Processes on the production async executor, and remembers every acknowledgment the container refused. */
    static class SlowConsumer extends AbstractAsyncConsumer<String, String> {
        final List<String> processed = new CopyOnWriteArrayList<>();
        final List<String> rejectedAcks = new CopyOnWriteArrayList<>();
        volatile long processingMs;
        /** Records are not finished before this time, so a held record can come due behind one in progress. */
        volatile long busyUntil;

        @KafkaListener(topics = Topics.READY_FOR_VALIDATION, containerFactory = "manualAckListenerContainerFactory")
        public void consume(ConsumerRecord<String, String> record, Acknowledgment acknowledgment) {
            doConsume(record, () -> {
                try {
                    acknowledgment.acknowledge();
                } catch (RuntimeException e) {
                    rejectedAcks.add(e.getMessage());
                    throw e;
                }
            });
        }

        @Override
        protected void process(ConsumerRecord<String, String> record) throws Exception {
            Thread.sleep(Math.max(processingMs, busyUntil - System.currentTimeMillis()));
            processed.add(record.value());
        }
    }

    @Autowired private KafkaTemplate<String, Object> template;
    @Autowired private KafkaListenerEndpointRegistry registry;
    @Autowired private SlowConsumer consumer;
    @Value("${spring.embedded.kafka.brokers}") private String brokers;

    private MessageListenerContainer retryContainer;

    @BeforeEach
    void stopContainers() {
        retryContainer = registry.getAllListenerContainers().stream()
                .filter(c -> List.of(c.getContainerProperties().getTopics()).contains(RETRY_TOPIC))
                .findFirst().orElseThrow();
        // All stopped, so that every record is waiting on the broker and a multi-record poll is possible. Only the
        // retry container is started again: the main one shares its group, and joining late would rebalance the
        // partitions away mid-record, which rejects the ack for a reason this test is not about.
        registry.getAllListenerContainers().forEach(MessageListenerContainer::stop);
        consumer.processingMs = 0;
        consumer.busyUntil = 0;
        consumer.processed.clear();
        consumer.rejectedAcks.clear();
    }

    @Test
    void recordStillProcessing_isCommitted_whenAHeldRecordComesDue() throws Exception {
        List<String> sent = new ArrayList<>();
        long now = System.currentTimeMillis();
        // Far enough ahead that the container has joined its group and polled before the record is due.
        long heldUntil = now + 8_000;
        consumer.busyUntil = heldUntil + 2_000;
        // The same on both partitions, so it does not matter which one the poll returns first.
        for (int partition = 0; partition < PARTITIONS; partition++) {
            sent.add(send(partition, "due-" + partition, now));
            sent.add(send(partition, "held-" + partition, heldUntil));
        }

        assertDrains(sent);
    }

    @Test
    void manyDelayedRecords_allCommit() throws Exception {
        consumer.processingMs = 20;
        List<String> sent = new ArrayList<>();
        long now = System.currentTimeMillis();
        for (int i = 0; i < 150; i++) {
            sent.add(send(i % PARTITIONS, "record-" + i, now + 1_000 + i * 30L));
        }

        assertDrains(sent);
    }

    private String send(int partition, String value, long dueAt) throws Exception {
        ProducerRecord<String, Object> record = new ProducerRecord<>(RETRY_TOPIC, partition, "key", value);
        record.headers().add(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP, BigInteger.valueOf(dueAt).toByteArray());
        template.send(record).get();
        return value;
    }

    private void assertDrains(List<String> sent) throws Exception {
        retryContainer.start();
        long deadline = System.currentTimeMillis() + 60_000;
        while (consumer.processed.size() < sent.size() || !committedOffsets().equals(endOffsets())) {
            if (System.currentTimeMillis() > deadline) {
                fail("The retry topic did not drain: processed " + consumer.processed.size() + " of " + sent.size()
                        + ", committed " + committedOffsets() + ", end " + endOffsets()
                        + ", rejected acks " + consumer.rejectedAcks);
            }
            Thread.sleep(200);
        }
        assertEquals(List.of(), consumer.rejectedAcks);
        assertEquals(sent.stream().sorted().toList(), consumer.processed.stream().sorted().toList());
    }

    private Map<TopicPartition, Long> committedOffsets() throws Exception {
        try (Admin admin = admin()) {
            return admin.listConsumerGroupOffsets(retryContainer.getGroupId())
                    .partitionsToOffsetAndMetadata().get().entrySet().stream()
                    .filter(entry -> entry.getKey().topic().equals(RETRY_TOPIC) && entry.getValue() != null)
                    .collect(Collectors.toMap(Map.Entry::getKey, entry -> entry.getValue().offset()));
        }
    }

    private Map<TopicPartition, Long> endOffsets() throws Exception {
        Set<TopicPartition> partitions = IntStream.range(0, PARTITIONS)
                .mapToObj(p -> new TopicPartition(RETRY_TOPIC, p)).collect(Collectors.toSet());
        try (Admin admin = admin()) {
            return admin.listOffsets(partitions.stream().collect(Collectors.toMap(tp -> tp, tp -> OffsetSpec.latest())))
                    .all().get().entrySet().stream()
                    .collect(Collectors.toMap(Map.Entry::getKey, entry -> entry.getValue().offset()));
        }
    }

    private Admin admin() {
        return Admin.create(Map.of(AdminClientConfig.BOOTSTRAP_SERVERS_CONFIG, brokers));
    }
}
