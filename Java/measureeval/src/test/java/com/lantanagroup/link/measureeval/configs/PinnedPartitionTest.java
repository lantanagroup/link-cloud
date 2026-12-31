package com.lantanagroup.link.measureeval.configs;

import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import com.lantanagroup.link.shared.kafka.Topics;
import org.apache.kafka.clients.admin.Admin;
import org.apache.kafka.clients.admin.AdminClientConfig;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.TopicPartition;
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
import org.springframework.kafka.core.ConsumerFactory;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.DefaultErrorHandler;
import org.springframework.kafka.retrytopic.RetryTopicConfiguration;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.kafka.test.context.EmbeddedKafka;
import org.springframework.test.annotation.DirtiesContext;
import org.springframework.test.context.TestPropertySource;

import java.time.Duration;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.Callable;
import java.util.concurrent.CopyOnWriteArrayList;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.fail;

/**
 * With {@code link.resources-normalized.partition} set, the service reads one ResourcesNormalized partition,
 * commits it while its other listeners are active, and still retries through the ordinary -Retry listener.
 * Runs the production container factories and retry configuration against an embedded broker.
 */
@SpringBootTest(classes = PinnedPartitionTest.TestConfig.class)
@DirtiesContext
@EmbeddedKafka(partitions = 2, topics = {Topics.RESOURCES_NORMALIZED, Topics.RESOURCES_NORMALIZED_RETRY,
        Topics.EVALUATION_REQUESTED, Topics.EVALUATION_REQUESTED_RETRY})
@TestPropertySource(properties = {
        "spring.kafka.bootstrap-servers=${spring.embedded.kafka.brokers}",
        "spring.kafka.consumer.group-id=" + PinnedPartitionTest.GROUP,
        "spring.kafka.consumer.auto-offset-reset=earliest",
        "spring.kafka.producer.key-serializer=org.apache.kafka.common.serialization.StringSerializer",
        "spring.kafka.producer.value-serializer=org.apache.kafka.common.serialization.StringSerializer",
        "spring.kafka.consumer.key-deserializer=org.apache.kafka.common.serialization.StringDeserializer",
        "spring.kafka.consumer.value-deserializer=org.apache.kafka.common.serialization.StringDeserializer"
})
class PinnedPartitionTest {

    static final String GROUP = "pinned-partition-test";
    private static final int PINNED = 1;
    private static final String FAIL_ONCE = "fail-once";

    @EnableKafka
    @Configuration
    @ImportAutoConfiguration(KafkaAutoConfiguration.class)
    static class TestConfig {
        private final KafkaConfig production = new KafkaConfig();

        @Bean
        ConcurrentKafkaListenerContainerFactory<String, Object> manualAckListenerContainerFactory(
                ConsumerFactory<String, Object> consumerFactory) {
            return production.manualAckListenerContainerFactory(consumerFactory, new DefaultErrorHandler(), PINNED);
        }

        @Bean
        ConcurrentKafkaListenerContainerFactory<String, Object> retryListenerContainerFactory(
                ConsumerFactory<String, Object> consumerFactory) {
            return production.retryListenerContainerFactory(consumerFactory, new DefaultErrorHandler());
        }

        @Bean
        RetryTopicConfiguration retryTopics(
                KafkaTemplate<String, Object> template,
                @Qualifier("retryListenerContainerFactory")
                ConcurrentKafkaListenerContainerFactory<String, Object> retryFactory) {
            return production.measureEvalRetryTopics(template, retryFactory);
        }

        @Bean
        ResourcesConsumer resourcesConsumer(KafkaTemplate<String, Object> template) {
            return new ResourcesConsumer(template);
        }

        @Bean
        OtherConsumer otherConsumer() {
            return new OtherConsumer();
        }
    }

    static class ResourcesConsumer extends AbstractAsyncConsumer<String, String> {
        /** "topic-partition:value" of every delivery. */
        final List<String> delivered = new CopyOnWriteArrayList<>();
        final List<String> rejectedAcks = new CopyOnWriteArrayList<>();

        ResourcesConsumer(KafkaTemplate<String, Object> template) {
            super(RetryTopicRecovererFactory.create(template, Topics.RESOURCES_NORMALIZED_RETRY,
                    Topics.RESOURCES_NORMALIZED_ERROR, oneRetry(), Set.of()));
        }

        private static KafkaRetryConfig oneRetry() {
            var config = new KafkaRetryConfig();
            config.setConsumerRetryDuration(List.of(Duration.ofSeconds(1)));
            return config;
        }

        @KafkaListener(topics = Topics.RESOURCES_NORMALIZED, containerFactory = "manualAckListenerContainerFactory")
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
        protected void process(ConsumerRecord<String, String> record) {
            delivered.add(record.topic() + "-" + record.partition() + ":" + record.value());
            if (record.value().equals(FAIL_ONCE) && record.topic().equals(Topics.RESOURCES_NORMALIZED)) {
                throw new IllegalStateException("temporary");
            }
        }
    }

    /** Another listener of the same factory and group, which must go on reading every partition. */
    static class OtherConsumer extends AbstractAsyncConsumer<String, String> {
        final List<String> processed = new CopyOnWriteArrayList<>();

        @KafkaListener(topics = Topics.EVALUATION_REQUESTED, containerFactory = "manualAckListenerContainerFactory")
        public void consume(ConsumerRecord<String, String> record, Acknowledgment acknowledgment) {
            doConsume(record, acknowledgment);
        }

        @Override
        protected void process(ConsumerRecord<String, String> record) {
            processed.add(record.value());
        }
    }

    @Autowired private KafkaTemplate<String, Object> template;
    @Autowired private ResourcesConsumer resources;
    @Autowired private OtherConsumer other;
    @Value("${spring.embedded.kafka.brokers}") private String brokers;

    @Test
    void readsAndCommitsOnlyItsPartition_andStillRetries() throws Exception {
        // First, so that the shared group has active members by the time the pinned listener commits.
        send(Topics.EVALUATION_REQUESTED, 0, "other-0");
        send(Topics.EVALUATION_REQUESTED, 1, "other-1");
        await("the other listener to read both partitions", () -> other.processed.size() == 2);

        send(Topics.RESOURCES_NORMALIZED, 0, "not-ours");
        send(Topics.RESOURCES_NORMALIZED, PINNED, "ours");
        send(Topics.RESOURCES_NORMALIZED, PINNED, FAIL_ONCE);

        var pinned = new TopicPartition(Topics.RESOURCES_NORMALIZED, PINNED);
        String pinnedGroup = GROUP + "-" + Topics.RESOURCES_NORMALIZED + "-" + PINNED;
        await("the retry, and the commit of both records", () -> resources.delivered.size() >= 3
                && Long.valueOf(2).equals(committed(pinnedGroup).get(pinned)));

        assertEquals(List.of(
                "ResourcesNormalized-1:ours",
                "ResourcesNormalized-1:" + FAIL_ONCE,
                "ResourcesNormalized-Retry-1:" + FAIL_ONCE), resources.delivered);
        assertEquals(List.of(), resources.rejectedAcks);
        assertEquals(Map.of(pinned, 2L), committed(pinnedGroup));
    }

    @Test
    void negativePartition_isRefused() {
        assertThrows(IllegalArgumentException.class,
                () -> new PinnedPartitionContainerFactory(Topics.RESOURCES_NORMALIZED, -1));
    }

    private void send(String topic, int partition, String value) throws Exception {
        template.send(new ProducerRecord<>(topic, partition, "key", value)).get();
    }

    private Map<TopicPartition, Long> committed(String group) throws Exception {
        try (Admin admin = Admin.create(Map.of(AdminClientConfig.BOOTSTRAP_SERVERS_CONFIG, brokers))) {
            var offsets = new java.util.HashMap<TopicPartition, Long>();
            admin.listConsumerGroupOffsets(group).partitionsToOffsetAndMetadata().get()
                    .forEach((partition, offset) -> offsets.put(partition, offset.offset()));
            return offsets;
        }
    }

    private void await(String what, Callable<Boolean> condition) throws Exception {
        long deadline = System.currentTimeMillis() + 60_000;
        while (!condition.call()) {
            if (System.currentTimeMillis() > deadline) {
                fail("Timed out waiting for " + what + ": delivered " + resources.delivered
                        + ", rejected acks " + resources.rejectedAcks);
            }
            Thread.sleep(200);
        }
    }
}
