package com.lantanagroup.link.validation.configs;

import ca.uhn.fhir.parser.DataFormatException;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.kafka.AsyncListener;
import com.lantanagroup.link.shared.exceptions.FhirParseException;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.ConsumerAckMetrics;
import com.lantanagroup.link.shared.kafka.Properties;
import com.lantanagroup.link.shared.kafka.RetryTopicRecoverer;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdated;
import com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdatedKey;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.retention.RetentionCompletionProducer;
import com.lantanagroup.link.shared.kafka.retention.RetentionParticipantRecoverers;
import com.lantanagroup.link.validation.records.ReadyForValidation;
import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import com.lantanagroup.link.validation.records.ValidationComplete;
import com.lantanagroup.link.validation.services.RetentionCheckRequestedConsumer;
import com.lantanagroup.link.validation.services.ShadowValidationConsumer;
import com.lantanagroup.link.validation.services.ValidationStageFailurePublisher;
import io.opentelemetry.api.OpenTelemetry;
import io.opentelemetry.instrumentation.kafkaclients.v2_6.KafkaTelemetry;
import org.apache.kafka.clients.consumer.ConsumerConfig;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerConfig;
import org.apache.kafka.common.TopicPartition;
import org.apache.kafka.common.serialization.*;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.boot.autoconfigure.condition.ConditionalOnProperty;
import org.springframework.boot.autoconfigure.kafka.KafkaProperties;
import org.springframework.boot.ssl.SslBundles;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Configuration;
import org.springframework.kafka.config.ConcurrentKafkaListenerContainerFactory;
import org.springframework.kafka.core.*;
import org.springframework.kafka.listener.*;
import org.springframework.kafka.retrytopic.RetryTopicConfiguration;
import org.springframework.kafka.retrytopic.RetryTopicConfigurationBuilder;
import org.springframework.kafka.support.serializer.*;
import org.springframework.messaging.MessageHandlingException;
import org.springframework.util.backoff.FixedBackOff;

import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.function.BiConsumer;
import java.util.regex.Pattern;
import java.util.stream.Collectors;

@Configuration
public class KafkaConfig {
    private static <T> Map<Pattern, T> byPattern(Map<String, T> map) {
        return map.entrySet().stream().collect(Collectors.toMap(
                entry -> Pattern.compile(Pattern.quote(entry.getKey())),
                Map.Entry::getValue));
    }

    @Bean
    public DeadLetterPublishingRecoverer deadLetterPublishingRecoverer(KafkaTemplate<?, ?> compressedKafkaTemplate) {
        DeadLetterPublishingRecoverer recoverer = new DeadLetterPublishingRecoverer(compressedKafkaTemplate, (record, exception) ->
                new TopicPartition(record.topic() + "-Error", record.partition()));
        recoverer.setLogRecoveryRecord(true);
        return recoverer;
    }

    @Bean
    public DefaultErrorHandler defaultErrorHandler(@Qualifier("deadLetterPublishingRecoverer") ConsumerRecordRecoverer recoverer) {
        DefaultErrorHandler errorHandler = new DefaultErrorHandler(recoverer, new FixedBackOff(0L, 0L));
        errorHandler.setSeekAfterError(false);
        return errorHandler;
    }

    @Bean
    public Deserializer<?> keyDeserializer(ObjectMapper objectMapper) {
        Map<String, Deserializer<?>> deserializers = Map.of(
                Topics.READY_FOR_VALIDATION, new JsonDeserializer<>(ReadyForValidation.Key.class, objectMapper),
                Topics.READY_FOR_VALIDATION_RETRY, new JsonDeserializer<>(ReadyForValidation.Key.class, objectMapper),
                Topics.READY_FOR_VALIDATION_ERROR, new JsonDeserializer<>(ReadyForValidation.Key.class, objectMapper),
                ShadowCompareEvent.TOPIC, new StringDeserializer(),
                // Keyed by the cleanup id, a plain string. A topic with no entry here reads as null.
                Topics.RETENTION_CHECK_REQUESTED, new StringDeserializer(),
                Topics.RETENTION_CHECK_REQUESTED_RETRY, new StringDeserializer(),
                Topics.RETENTION_CHECK_REQUESTED_ERROR, new StringDeserializer());
        return new ErrorHandlingDeserializer<>(
                new DelegatingByTopicDeserializer(byPattern(deserializers), new VoidDeserializer()));
    }

    @Bean
    public Deserializer<?> valueDeserializer(ObjectMapper objectMapper) {
        Map<String, Deserializer<?>> deserializers = Map.of(
                Topics.READY_FOR_VALIDATION, new JsonDeserializer<>(ReadyForValidation.class, objectMapper),
                Topics.READY_FOR_VALIDATION_RETRY, new JsonDeserializer<>(ReadyForValidation.class, objectMapper),
                Topics.READY_FOR_VALIDATION_ERROR, new JsonDeserializer<>(ReadyForValidation.class, objectMapper),
                ShadowCompareEvent.TOPIC, new JsonDeserializer<>(ShadowCompareEvent.class, objectMapper),
                // Built from the Spring ObjectMapper: Report writes PascalCase names, and only that mapper's
                // case-insensitive settings read them (dev-docs/retention-events.md).
                Topics.RETENTION_CHECK_REQUESTED, new JsonDeserializer<>(RetentionCheckRequested.class, objectMapper),
                Topics.RETENTION_CHECK_REQUESTED_RETRY,
                new JsonDeserializer<>(RetentionCheckRequested.class, objectMapper),
                Topics.RETENTION_CHECK_REQUESTED_ERROR,
                new JsonDeserializer<>(RetentionCheckRequested.class, objectMapper));
        return new ErrorHandlingDeserializer<>(
                new DelegatingByTopicDeserializer(byPattern(deserializers), new VoidDeserializer()));
    }

    @Bean
    public ConsumerFactory<?, ?> consumerFactory(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Deserializer<?> keyDeserializer,
            Deserializer<?> valueDeserializer,
            KafkaTelemetry kafkaTelemetry) {
        Map<String, Object> consumerProperties = properties.buildConsumerProperties(sslBundles.getIfAvailable());
        consumerProperties.putAll(kafkaTelemetry.consumerInterceptorConfigProperties());
        return new DefaultKafkaConsumerFactory<>(consumerProperties, keyDeserializer, valueDeserializer);
    }

    @Bean
    public Serializer<?> keySerializer(ObjectMapper objectMapper) {
        Map<Class<?>, Serializer<?>> serializers = Map.of(
                String.class, new StringSerializer(),
                ReadyForValidation.Key.class, getJsonSerializer(objectMapper, ReadyForValidation.Key.class),
                ReportStatusUpdatedKey.class, getJsonSerializer(objectMapper, ReportStatusUpdatedKey.class),
                // A record whose key fails to deserialize carries raw bytes, and those bytes are what the
                // dead-letter publisher must write. Without this delegate the publication throws and the
                // container redelivers the record forever, blocking the partition.
                byte[].class, new ByteArraySerializer()
        );
        return new DelegatingByTypeSerializer(serializers);
    }

    @Bean
    public Serializer<?> valueSerializer(ObjectMapper objectMapper) {
        Map<Class<?>, Serializer<?>> serializers = Map.of(
                String.class, new StringSerializer(),
                ValidationComplete.class, getJsonSerializer(objectMapper, ValidationComplete.class),
                ReportStatusUpdated.class, getJsonSerializer(objectMapper, ReportStatusUpdated.class),
                ReadyForValidation.class, getJsonSerializer(objectMapper, ReadyForValidation.class),
                ShadowCompareEvent.class, getJsonSerializer(objectMapper, ShadowCompareEvent.class),
                RetentionCheckComplete.class, getJsonSerializer(objectMapper, RetentionCheckComplete.class),
                // The request itself is written again when the recoverer moves it to -Retry or -Error.
                RetentionCheckRequested.class, getJsonSerializer(objectMapper, RetentionCheckRequested.class),
                // A record that fails deserialization reaches the dead-letter publisher as the raw byte[]
                // that could not be parsed — there is no bound type to serialize. Without this delegate the
                // publication throws, DefaultErrorHandler cannot recover, and the container redelivers the
                // record forever, blocking the partition and stranding every message behind it.
                byte[].class, new ByteArraySerializer()
        );
        return new DelegatingByTypeSerializer(serializers);
    }

    private Serializer<?> getJsonSerializer(ObjectMapper objectMapper, Class<?> type) {
        return new JsonSerializer<>(objectMapper.constructType(type), objectMapper).noTypeInfo();
    }

    private <K, V> ProducerFactory<K, V> getProducerFactory(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Serializer<K> keySerializer,
            Serializer<V> valueSerializer,
            KafkaTelemetry kafkaTelemetry,
            Map<String, Object> customProperties) {
        Map<String, Object> producerProperties = new HashMap<>(properties.buildProducerProperties(sslBundles.getIfAvailable()));
        producerProperties.putAll(customProperties);
        producerProperties.putAll(kafkaTelemetry.producerInterceptorConfigProperties());
        return new DefaultKafkaProducerFactory<>(producerProperties, keySerializer, valueSerializer);
    }

    @Bean
    public ProducerFactory<?, ?> producerFactory(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Serializer<?> keySerializer,
            Serializer<?> valueSerializer,
            KafkaTelemetry kafkaTelemetry) {
        return getProducerFactory(properties, sslBundles, keySerializer, valueSerializer, kafkaTelemetry, Map.of());
    }

    @Bean
    public KafkaTemplate<?, ?> compressedKafkaTemplate(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Serializer<?> keySerializer,
            Serializer<?> valueSerializer,
            KafkaTelemetry kafkaTelemetry) {
        Map<String, Object> overrides = new HashMap<>();
        overrides.put(ProducerConfig.COMPRESSION_TYPE_CONFIG, "zstd");
        return new KafkaTemplate<>(getProducerFactory(properties,
                                                      sslBundles,
                                                      keySerializer,
                                                      valueSerializer,
                                                      kafkaTelemetry,
                                                      overrides));
    }

    @Bean
    public KafkaTemplate<?, ?> defaultKafkaTemplate(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Serializer<?> keySerializer,
            Serializer<?> valueSerializer,
            KafkaTelemetry kafkaTelemetry) {
        return new KafkaTemplate<>(getProducerFactory(properties,
                                                      sslBundles,
                                                      keySerializer,
                                                      valueSerializer,
                                                      kafkaTelemetry,
                                                      Map.of()));
    }

    @Bean
    public KafkaTemplate<String, String> healthKafkaTemplate(
            KafkaProperties properties,
            ObjectProvider<SslBundles> sslBundles,
            Serializer<String> keySerializer,
            Serializer<String> valueSerializer,
            KafkaTelemetry kafkaTelemetry) {
        return new KafkaTemplate<>(getProducerFactory(properties,
                                                      sslBundles,
                                                      keySerializer,
                                                      valueSerializer,
                                                      kafkaTelemetry,
                                                      Map.of(ProducerConfig.MAX_BLOCK_MS_CONFIG,
                                                             Properties.MAX_BLOCK_MS_CONFIG,
                                                             ProducerConfig.RETRIES_CONFIG,
                                                             0)));
    }

    // ============================== Retry Infrastructure ==============================

    /**
     * Exceptions that can never succeed on retry (malformed content / deserialization); routed
     * straight to the error topic.
     */
    static final Set<Class<? extends Throwable>> NON_RETRYABLE = Set.of(
            FhirParseException.class,
            ValidationException.class,
            MessageHandlingException.class,
            DataFormatException.class,
            DeserializationException.class);

    private RetryTopicRecoverer createRetryTopicRecoverer(
            KafkaTemplate<?, ?> kafkaTemplate,
            String retryTopic,
            String errorTopic,
            KafkaRetryConfig retryConfig,
            BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter) {
        return RetryTopicRecovererFactory.create(
                kafkaTemplate, retryTopic, errorTopic, retryConfig, NON_RETRYABLE, onDeadLetter);
    }

    // Shadow comparison runs on its own container and consumer group, so its pace, lag, and failures
    // can never affect the primary validation consumer.
    @Bean
    public ConcurrentMessageListenerContainer<String, ShadowCompareEvent> shadowCompareEventContainer(
            ConcurrentKafkaListenerContainerFactory<String, ShadowCompareEvent> factory,
            ShadowValidationConsumer consumer) {
        ConcurrentMessageListenerContainer<String, ShadowCompareEvent> container =
                getAsyncListenerContainer(factory, consumer, ShadowCompareEvent.TOPIC);
        container.getContainerProperties().setGroupId("validation-shadow");
        return container;
    }

    private <K, V> ConcurrentMessageListenerContainer<K, V> getAsyncListenerContainer(
            ConcurrentKafkaListenerContainerFactory<K, V> factory,
            AsyncListener<?, ?> listener,
            String... topics) {
        ConcurrentMessageListenerContainer<K, V> container = factory.createContainer(topics);
        ContainerProperties containerProperties = container.getContainerProperties();
        containerProperties.setAckMode(ContainerProperties.AckMode.MANUAL_IMMEDIATE);
        containerProperties.setAsyncAcks(true);
        containerProperties.setMessageListener(listener);
        return container;
    }

    @Bean
    public ConsumerRecordRecoverer readyForValidationRecoverer(
            @Qualifier("compressedKafkaTemplate")
            KafkaTemplate<?, ?> kafkaTemplate,
            KafkaRetryConfig retryConfig,
            ValidationStageFailurePublisher validationStageFailurePublisher) {

        // onDeadLetter runs only after a durable publish to ReadyForValidation-Error.
        // Deserialization failures use deadLetterPublishingRecoverer instead and have no report or
        // patient id, so they do not publish a status event.
        return createRetryTopicRecoverer(
                kafkaTemplate,
                Topics.READY_FOR_VALIDATION_RETRY,
                Topics.READY_FOR_VALIDATION_ERROR,
                retryConfig,
                validationStageFailurePublisher::publishFinalFailure
        );
    }

    @Bean
    public RetentionCompletionProducer retentionCompletionProducer(
            @Qualifier("defaultKafkaTemplate") KafkaTemplate<String, RetentionCheckComplete> template) {
        return new RetentionCompletionProducer(
                RetentionCheckRequestedConsumer.SERVICE_NAME,
                RetentionCheckRequestedConsumer.FAILURE_DESCRIPTION,
                template);
    }

    @Bean
    public ConsumerRecordRecoverer retentionCheckRequestedRecoverer(
            @Qualifier("compressedKafkaTemplate")
            KafkaTemplate<?, ?> kafkaTemplate,
            KafkaRetryConfig retryConfig,
            RetentionCompletionProducer completionProducer) {

        return RetentionParticipantRecoverers.create(kafkaTemplate, retryConfig, NON_RETRYABLE, completionProducer);
    }

    @Bean
    @ConditionalOnProperty(prefix = "spring.kafka.retry", name = "disable-retry-consumer", havingValue = "false", matchIfMissing = true)
    public RetryTopicConfiguration validationRetryTopics(
            @Qualifier("compressedKafkaTemplate") KafkaTemplate<String, Object> template,
            @Qualifier("retryListenerContainerFactory")
            ConcurrentKafkaListenerContainerFactory<Object, Object> retryListenerContainerFactory) {
        return RetryTopicConfigurationBuilder
                .newInstance()
                .concurrency(1)
                .listenerFactory(retryListenerContainerFactory)
                .includeTopics(List.of(Topics.READY_FOR_VALIDATION, Topics.RETENTION_CHECK_REQUESTED))
                .retryTopicSuffix("-Retry")
                .dltSuffix("-Error")
                .notRetryOn(DeserializationException.class)
                .useSingleTopicForSameIntervals()
                .doNotAutoCreateRetryTopics()
                // Keep the DLT in the destination chain — it is the routing target for container-thread
                // poison (see notRetryOn above), so removing it with doNotConfigureDlt() would leave a
                // malformed record with no destination and drop it instead of preserving it.
                // Only suppress its *listener*: nothing consumes -Error (there is no @DltHandler), so the
                // container it would otherwise start just re-reads each dead letter, fails again on the
                // same bytes, and commits the offset — which both doubles the error logging for poison
                // and advances the group past records that dead-letter replay will need to re-read.
                .autoStartDltHandler(false)
                .create(template);
    }

    @Bean
    public ConsumerAckMetrics consumerAckMetrics(OpenTelemetry openTelemetry) {
        return new ConsumerAckMetrics(openTelemetry);
    }

    @Bean
    public ConcurrentKafkaListenerContainerFactory<Object, Object> manualAckListenerContainerFactory(
            ConsumerFactory<Object, Object> consumerFactory,
            @Qualifier("defaultErrorHandler") CommonErrorHandler errorHandler) {
        return createManualAckFactory(consumerFactory, errorHandler);
    }

    /**
     * For the -Retry listeners: one record per poll. The container holds a record that is not due yet and
     * resubmits it later, and resubmitting makes spring-kafka forget every other offset still waiting for an
     * async ack (GH-4879), so those acks are rejected. With one record there is no other offset to forget.
     * Not configurable, because correctness depends on it. See measureeval/docs/kafka-retry-architecture.txt,
     * section 9.
     */
    @Bean
    public ConcurrentKafkaListenerContainerFactory<Object, Object> retryListenerContainerFactory(
            ConsumerFactory<Object, Object> consumerFactory,
            @Qualifier("defaultErrorHandler") CommonErrorHandler errorHandler) {
        ConcurrentKafkaListenerContainerFactory<Object, Object> factory =
                createManualAckFactory(consumerFactory, errorHandler);
        // Must be set on each container: the factory does not copy its own kafkaConsumerProperties to them.
        factory.setContainerCustomizer(container -> container.getContainerProperties()
                .getKafkaConsumerProperties()
                .setProperty(ConsumerConfig.MAX_POLL_RECORDS_CONFIG, "1"));
        return factory;
    }

    private static ConcurrentKafkaListenerContainerFactory<Object, Object> createManualAckFactory(
            ConsumerFactory<Object, Object> consumerFactory,
            CommonErrorHandler errorHandler) {
        ConcurrentKafkaListenerContainerFactory<Object, Object> factory =
                new ConcurrentKafkaListenerContainerFactory<>();
        factory.setConsumerFactory(consumerFactory);
        factory.getContainerProperties().setAckMode(ContainerProperties.AckMode.MANUAL_IMMEDIATE);
        factory.getContainerProperties().setAsyncAcks(true);
        factory.setCommonErrorHandler(errorHandler);
        return factory;
    }
}
