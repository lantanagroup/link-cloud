package com.lantanagroup.link.measureeval.configs;

import ca.uhn.fhir.parser.DataFormatException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.MapperFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.lantanagroup.link.measureeval.exceptions.ResourceCacheUnavailableException;
import com.lantanagroup.link.measureeval.records.ResourcesNormalized;
import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.exceptions.FhirParseException;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.RetryTopicRecoverer;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import com.lantanagroup.link.shared.kafka.retention.RetentionCompletionProducer;
import com.lantanagroup.link.shared.kafka.retention.RetentionRequestFailedException;
import org.apache.kafka.clients.consumer.ConsumerConfig;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.Node;
import org.apache.kafka.common.PartitionInfo;
import org.apache.kafka.common.header.internals.RecordHeaders;
import org.apache.kafka.common.serialization.Deserializer;
import org.apache.kafka.common.serialization.Serializer;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.opencds.cqf.cql.engine.exception.CqlException;
import org.opencds.cqf.cql.engine.exception.InvalidOperatorArgument;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.data.redis.RedisConnectionFailureException;
import org.springframework.http.converter.json.Jackson2ObjectMapperBuilder;
import org.springframework.kafka.config.ConcurrentKafkaListenerContainerFactory;
import org.springframework.kafka.core.ConsumerFactory;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.DefaultErrorHandler;
import org.springframework.kafka.listener.ListenerExecutionFailedException;
import org.springframework.kafka.retrytopic.RetryTopicConfiguration;
import org.springframework.kafka.retrytopic.RetryTopicHeaders;
import org.springframework.kafka.support.serializer.DelegatingByTypeSerializer;
import org.springframework.kafka.support.serializer.DeserializationException;
import org.springframework.messaging.MessageHandlingException;
import org.springframework.messaging.support.GenericMessage;

import java.io.IOException;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.time.Duration;
import java.time.OffsetDateTime;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletableFuture;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.*;

class KafkaConfigTest {

    @Test
    @SuppressWarnings("unchecked")
    void statusSerializersUseCanonicalWireContract() throws Exception {
        var config = new KafkaConfig();
        var mapper = new LinkConfig().objectMapper(new org.springframework.http.converter.json.Jackson2ObjectMapperBuilder());
        var keySerializer = (Serializer<Object>) config.keySerializer(mapper);
        var valueSerializer = (Serializer<Object>) config.valueSerializer(mapper);
        var key = new com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdatedKey("report-1", "patient-1");
        assertEquals("{\"reportId\":\"report-1\",\"patientId\":\"patient-1\"}",
                new String(keySerializer.serialize("ReportStatusUpdated", key), java.nio.charset.StandardCharsets.UTF_8));
        var timestamp = java.time.OffsetDateTime.parse("2026-11-10T20:00:00Z");
        var event = com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdated.builder()
                .reportScheduleId("report-1").patientId("patient-1").correlationId("correlation-1")
                .status(com.lantanagroup.link.shared.kafka.records.reportstatus.PatientReportingStatus.INITIAL_EVALUATION)
                .success(true).reportable(false).timestamp(timestamp).build();
        var json = mapper.readTree(valueSerializer.serialize("ReportStatusUpdated", event));
        assertEquals("InitialEvaluation", json.get("status").asText());
        assertTrue(json.get("isSuccess").asBoolean());
        assertFalse(json.get("reportable").asBoolean());
        assertEquals(timestamp, java.time.OffsetDateTime.parse(json.get("timestamp").asText()));
        assertFalse(json.has("validationResult"));
    }

    @Test
    void resourcesNormalizedKey_isThePlainFacilityId_onEveryTopicOfTheMessage() {
        Deserializer<?> deserializer = new KafkaConfig().keyDeserializer(new ObjectMapper());

        for (String topic : List.of(Topics.RESOURCES_NORMALIZED, Topics.RESOURCES_NORMALIZED_RETRY,
                Topics.RESOURCES_NORMALIZED_ERROR)) {
            assertEquals("facility-1",
                    deserializer.deserialize(topic, new RecordHeaders(), "facility-1".getBytes(StandardCharsets.UTF_8)), topic);
        }
    }

    /** The recoverer writes the value again on -Retry, so the patient id has to survive the round trip. */
    @Test
    @SuppressWarnings("unchecked")
    void resourcesNormalizedValue_keepsThePatientId_whenItIsWrittenAgain() {
        KafkaConfig config = new KafkaConfig();
        ObjectMapper mapper = Jackson2ObjectMapperBuilder.json()
                .featuresToEnable(MapperFeature.ACCEPT_CASE_INSENSITIVE_PROPERTIES, MapperFeature.ACCEPT_CASE_INSENSITIVE_ENUMS)
                .build();
        var fromNormalization = """
                {"PatientId":"Patient/patient-1","QueryType":"Initial","CacheKey":"correlation-1","ScheduledReports":[]}
                """.getBytes(StandardCharsets.UTF_8);

        var value = (ResourcesNormalized) config.valueDeserializer(mapper)
                .deserialize(Topics.RESOURCES_NORMALIZED, new RecordHeaders(), fromNormalization);
        byte[] rewritten = ((Serializer<Object>) config.valueSerializer(mapper))
                .serialize(Topics.RESOURCES_NORMALIZED_RETRY, value);
        var retried = (ResourcesNormalized) config.valueDeserializer(mapper)
                .deserialize(Topics.RESOURCES_NORMALIZED_RETRY, new RecordHeaders(), rewritten);

        assertEquals("patient-1", value.getPatientId());
        assertEquals("patient-1", retried.getPatientId());
        assertEquals("correlation-1", retried.getCacheKey());
    }

    @Test
    void keySerializer_ShouldHandleString() {
        KafkaConfig kafkaConfig = new KafkaConfig();
        ObjectMapper objectMapper = new ObjectMapper();
        
        Serializer<?> serializer = kafkaConfig.keySerializer(objectMapper);
        
        String key = "test-key";
        byte[] serialized = ((Serializer<Object>) serializer).serialize("test-topic", key);
        
        assertNotNull(serialized);
        assertEquals(key, new String(serialized));
    }

    // ---- isNonRetryable: poison classification used by the retry destination resolver ------------
    //
    // These exercise the SHARED classifier against the SERVICE'S OWN production poison set
    // (KafkaConfig.NON_RETRYABLE) — not a local copy — so adding/removing a type in production, or a
    // change to the cause-chain walk, is caught here rather than passing against a stale duplicate.

    private static boolean isNonRetryable(Throwable t) {
        return RetryTopicRecovererFactory.isNonRetryable(t, KafkaConfig.NON_RETRYABLE);
    }

    /** A failure raised inside CQL evaluation, shaped as the engine raises it: the cause wrapped in a CqlException. */
    private static CqlException cqlEvaluationFailure() {
        NullPointerException cause = new NullPointerException("Cannot invoke \"IPrimitiveType.getValueAsString()\"");
        return new CqlException(cause.getMessage(), cause);
    }

    @Test
    void validationException_isNonRetryable() {
        assertTrue(isNonRetryable(new ValidationException("Query Type is null.")));
    }

    @Test
    void dataFormatException_isNonRetryable() {
        assertTrue(isNonRetryable(new DataFormatException("malformed FHIR")));
    }

    @Test
    void fhirParseException_isNonRetryable() {
        assertTrue(isNonRetryable(new FhirParseException(new DataFormatException("bad"))));
    }

    @Test
    void messageHandlingException_isNonRetryable() {
        assertTrue(isNonRetryable(new MessageHandlingException(new GenericMessage<>("payload"))));
    }

    @Test
    void deserializationException_isNonRetryable() {
        assertTrue(isNonRetryable(
                new DeserializationException("bad", new byte[0], false, new RuntimeException("x"))));
    }

    @Test
    void nestedDataFormatException_isNonRetryable() {
        // Mirrors the observed kafka_dlt-exception-cause-fqcn: DataFormatException nested as a cause.
        Throwable nested = new RuntimeException("wrapper",
                new IllegalStateException("middle", new DataFormatException("bad fhir")));
        assertTrue(isNonRetryable(nested));
    }

    @Test
    void cqlExceptionWrappingNullPointer_isNonRetryable() {
        // The engine wraps whatever an expression throws: the observed failure was a
        // NullPointerException in DynamicModelResolver.setValue, surfaced as a CqlException.
        assertTrue(isNonRetryable(cqlEvaluationFailure()));
    }

    @Test
    void cqlExceptionSubclass_isNonRetryable() {
        // Engine errors are CqlException subclasses; the classifier matches by instance, not exact type.
        assertTrue(isNonRetryable(new InvalidOperatorArgument("Expected Integer, found String")));
    }

    @Test
    void listenerFailureWrappingCqlException_isNonRetryable() {
        assertTrue(isNonRetryable(
                new ListenerExecutionFailedException("Listener failed", cqlEvaluationFailure())));
    }

    @Test
    void mongoLikeFailure_isRetryable() {
        // A transient infra outage (e.g. Mongo down) must NOT be treated as poison.
        assertFalse(isNonRetryable(new DataAccessResourceFailureException("mongo unavailable")));
    }

    @Test
    void genericRuntimeException_isRetryable() {
        assertFalse(isNonRetryable(new RuntimeException("transient boom")));
    }

    @Test
    void redisDown_isRetryable() {
        // Redis outage during a cache read is transient — must be retried, not dead-lettered.
        assertFalse(isNonRetryable(new RedisConnectionFailureException("redis unavailable")));
    }

    @Test
    void resourceCacheUnavailable_isRetryable() {
        // The explicit cache-outage error RedisResourceService now throws must also be retried, not poison.
        assertFalse(isNonRetryable(
                new ResourceCacheUnavailableException("cache down", new RedisConnectionFailureException("x"))));
    }

    @Test
    void nullThrowable_isRetryable() {
        assertFalse(isNonRetryable(null));
    }

    // ---- Destination resolver: drive the REAL RetryTopicRecovererFactory.create() wiring and assert
    //      which topic a failed record is routed to. Covers every resolver branch (disable / poison /
    //      exhausted -> -Error; transient with attempts remaining -> -Retry), using the production set.

    private static final String RETRY_TOPIC = "ResourcesNormalized-Retry";
    private static final String ERROR_TOPIC = "ResourcesNormalized-Error";

    private static ConsumerRecord<String, String> record() {
        return new ConsumerRecord<>("ResourcesNormalized", 0, 0L, "key", "value");
    }

    /** Pre-stamp the attempts header as if {@code attempts} retries already occurred. */
    private static void stampAttempts(ConsumerRecord<?, ?> record, int attempts) {
        record.headers().add(RetryTopicHeaders.DEFAULT_HEADER_ATTEMPTS,
                ByteBuffer.allocate(Integer.BYTES).putInt(attempts).array());
    }

    private static KafkaRetryConfig retryConfig(int maxAttempts, boolean disableRetryConsumer) {
        KafkaRetryConfig config = new KafkaRetryConfig();
        // effectiveMaxAttempts() == size + 1, so (maxAttempts - 1) delays yields exactly maxAttempts attempts.
        config.setConsumerRetryDuration(Collections.nCopies(Math.max(maxAttempts - 1, 0), Duration.ofSeconds(1)));
        config.setDisableRetryConsumer(disableRetryConsumer);
        return config;
    }

    /**
     * Builds the recoverer exactly as production does — {@link RetryTopicRecovererFactory#create} with
     * {@link KafkaConfig#NON_RETRYABLE} — drives a failed record through it, and returns the topic the
     * resolver published to. The {@link RetryTopicRecoverer} increments the attempts header before the
     * delegate resolves, so the resolver sees the post-increment count, mirroring runtime.
     */
    @SuppressWarnings("unchecked")
    private static String routedTopic(KafkaRetryConfig config, ConsumerRecord<String, String> record, Exception exception) {
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.completedFuture(null));

        RetryTopicRecoverer recoverer = RetryTopicRecovererFactory.create(
                template, RETRY_TOPIC, ERROR_TOPIC, config, KafkaConfig.NON_RETRYABLE);
        recoverer.accept(record, exception);

        ArgumentCaptor<ProducerRecord<Object, Object>> captor = ArgumentCaptor.forClass(ProducerRecord.class);
        verify(template).send(captor.capture());
        return captor.getValue().topic();
    }

    @Test
    void transientFailure_withAttemptsRemaining_routesToRetry() {
        assertEquals(RETRY_TOPIC,
                routedTopic(retryConfig(3, false), record(), new RuntimeException("transient boom")));
    }

    @Test
    void redisDown_withAttemptsRemaining_routesToRetry() {
        // A Redis outage must land in -Retry (transient), not -Error.
        assertEquals(RETRY_TOPIC,
                routedTopic(retryConfig(3, false), record(), new RedisConnectionFailureException("redis unavailable")));
    }

    @Test
    void poisonException_routesToError() {
        assertEquals(ERROR_TOPIC,
                routedTopic(retryConfig(3, false), record(), new ValidationException("Query Type is null.")));
    }

    @Test
    void nestedPoisonException_routesToError() {
        // Poison buried in the cause chain must still dead-letter, not retry.
        Exception nested = new RuntimeException("wrapper",
                new IllegalStateException("middle", new DataFormatException("bad fhir")));
        assertEquals(ERROR_TOPIC, routedTopic(retryConfig(3, false), record(), nested));
    }

    @Test
    void cqlEvaluationFailure_routesToError() {
        // Evaluation runs in memory, so the same record fails the same way every time: no -Retry hop.
        assertEquals(ERROR_TOPIC, routedTopic(retryConfig(3, false), record(), cqlEvaluationFailure()));
    }

    @Test
    void listenerFailureWrappingCqlException_routesToError() {
        Exception wrapped = new ListenerExecutionFailedException("Listener failed", cqlEvaluationFailure());
        assertEquals(ERROR_TOPIC, routedTopic(retryConfig(3, false), record(), wrapped));
    }

    @Test
    void resourceCacheUnavailable_withAttemptsRemaining_routesToRetry() {
        // The cache read happens outside the engine; an outage there must still land in -Retry.
        assertEquals(RETRY_TOPIC, routedTopic(retryConfig(3, false), record(),
                new ResourceCacheUnavailableException("cache down", new RedisConnectionFailureException("x"))));
    }

    @Test
    void disableRetryConsumer_routesToError_evenForTransient() {
        // disable-retry-consumer short-circuits everything straight to -Error.
        assertEquals(ERROR_TOPIC,
                routedTopic(retryConfig(3, true), record(), new RuntimeException("transient boom")));
    }

    @Test
    void exhaustedAttempts_routesToError() {
        // effectiveMaxAttempts = 3 (flat); a record already retried twice increments to attempt 3 == max.
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        assertEquals(ERROR_TOPIC,
                routedTopic(retryConfig(3, false), record, new RuntimeException("still failing")));
    }

    @Test
    void lastAttemptBeforeExhaustion_routesToRetry() {
        // Boundary: incremented attempt 2 < max 3 must still go to -Retry, not -Error.
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 1);
        assertEquals(RETRY_TOPIC,
                routedTopic(retryConfig(3, false), record, new RuntimeException("still failing")));
    }

    // ---- Retention (LEGLINK-1214). The request is read on three topics, from the request Report really writes: the
    //      fixtures shared with the .NET contract test, which are PascalCase. Read with the wrong mapper, every field
    //      comes back null with no error.

    private static final Path RETENTION_FIXTURES = Path.of("..", "shared", "src", "test", "resources", "retention");

    private static final List<String> RETENTION_REQUEST_TOPICS = List.of(
            Topics.RETENTION_CHECK_REQUESTED,
            Topics.RETENTION_CHECK_REQUESTED_RETRY,
            Topics.RETENTION_CHECK_REQUESTED_ERROR);

    /** The service's ObjectMapper bean, over a builder configured as application.yml configures Spring's. */
    private static ObjectMapper serviceMapper() {
        return new LinkConfig().objectMapper(new Jackson2ObjectMapperBuilder().featuresToEnable(
                MapperFeature.ACCEPT_CASE_INSENSITIVE_PROPERTIES, MapperFeature.ACCEPT_CASE_INSENSITIVE_ENUMS));
    }

    private static Object deserialize(Deserializer<?> deserializer, String topic, byte[] data) {
        RecordHeaders headers = new RecordHeaders();
        Object value = deserializer.deserialize(topic, headers, data);
        // ErrorHandlingDeserializer reports a failure in a header instead of throwing.
        assertFalse(headers.iterator().hasNext(), "deserialization failed on " + topic);
        return value;
    }

    private static RetentionCheckRequested scheduledRequest(String topic) throws IOException {
        byte[] scheduled = Files.readAllBytes(RETENTION_FIXTURES.resolve("retention-check-requested-scheduled.json"));
        return (RetentionCheckRequested) deserialize(
                new KafkaConfig().valueDeserializer(serviceMapper()), topic, scheduled);
    }

    @Test
    void retentionRequest_isReadAsReportWritesIt_onEveryRetentionTopic() throws IOException {
        Deserializer<?> keys = new KafkaConfig().keyDeserializer(serviceMapper());
        for (String topic : RETENTION_REQUEST_TOPICS) {
            RetentionCheckRequested request = scheduledRequest(topic);
            assertNotNull(request.getRetentionCleanupId(), topic);
            assertEquals(RetentionMode.SCRUB, request.getMode(), topic);
            assertFalse(request.getReports().isEmpty(), topic);
            assertNotNull(request.getReports().get(0).getFacilityId(), topic);
            assertNotNull(request.getReports().get(0).getReportScheduleId(), topic);
            assertEquals("cleanup-1",
                    deserialize(keys, topic, "cleanup-1".getBytes(StandardCharsets.UTF_8)), topic);
        }
    }

    @Test
    @SuppressWarnings("unchecked")
    void retentionRequestAndReply_canBeWritten() throws IOException {
        // Both serializers, as the service starts them: the key serializer changes the shared mapper's date format.
        ObjectMapper mapper = serviceMapper();
        KafkaConfig config = new KafkaConfig();
        config.keySerializer(mapper);
        Serializer<Object> serializer = (Serializer<Object>) config.valueSerializer(mapper);
        RetentionCheckRequested request = scheduledRequest(Topics.RETENTION_CHECK_REQUESTED);

        byte[] republished = serializer.serialize(Topics.RETENTION_CHECK_REQUESTED_RETRY, request);
        assertEquals(request, deserialize(
                config.valueDeserializer(mapper), Topics.RETENTION_CHECK_REQUESTED_RETRY, republished));

        JsonNode reply = mapper.readTree(serializer.serialize(Topics.RETENTION_CHECK_COMPLETE,
                RetentionCheckComplete.builder()
                        .serviceName("MeasureEval")
                        .completedDateTime(OffsetDateTime.parse("2026-10-01T06:12:30Z"))
                        .reports(List.of(RetentionCompletionProducer.failed("report-1", 7, "failed")))
                        .build()));
        assertEquals("2026-10-01T06:12:30Z", reply.get("completedDateTime").asText());
        assertEquals("Failed", reply.get("reports").get(0).get("status").asText());
        assertEquals(7, reply.get("reports").get(0).get("recordsAffected").asLong());
    }

    @Test
    @SuppressWarnings("unchecked")
    void everyRetriedTopic_isInTheOneRetryConfiguration() {
        RetryTopicConfiguration retryTopics = new KafkaConfig().measureEvalRetryTopics(
                mock(KafkaTemplate.class), mock(ConcurrentKafkaListenerContainerFactory.class));

        for (String topic : List.of(
                Topics.RESOURCES_NORMALIZED, Topics.EVALUATION_REQUESTED, Topics.RETENTION_CHECK_REQUESTED)) {
            assertTrue(retryTopics.hasConfigurationForTopics(new String[] {topic}), topic);
        }
    }

    /** Drives the production recoverer bean, and returns what it sent, in order: replies and republished requests. */
    @SuppressWarnings("unchecked")
    private static List<ProducerRecord<?, ?>> recoverRetentionRequest(int earlierAttempts, Exception failure)
            throws IOException {
        List<ProducerRecord<?, ?>> sent = new ArrayList<>();
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.send(any(ProducerRecord.class))).thenAnswer(invocation -> {
            sent.add(invocation.getArgument(0));
            return CompletableFuture.completedFuture(null);
        });
        KafkaTemplate<String, RetentionCheckComplete> replies = (KafkaTemplate<String, RetentionCheckComplete>)
                (KafkaTemplate<?, ?>) template;
        ConsumerRecord<String, Object> record = new ConsumerRecord<>(
                Topics.RETENTION_CHECK_REQUESTED, 0, 0L, "key", scheduledRequest(Topics.RETENTION_CHECK_REQUESTED));
        stampAttempts(record, earlierAttempts);

        KafkaConfig config = new KafkaConfig();
        config.retentionCheckRequestedRecoverer(
                template, retryConfig(3, false), config.retentionCompletionProducer(replies)).accept(record, failure);
        return sent;
    }

    private static void assertAddressedToMeasureEval(ProducerRecord<?, ?> republished) {
        assertEquals(List.of("MeasureEval"), ((RetentionCheckRequested) republished.value()).getParticipants());
        assertEquals("MeasureEval",
                Headers.getString(republished.headers().lastHeader(Headers.EXCEPTION_SERVICE).value()));
    }

    @Test
    void throttledRetentionRequest_isRetriedByMeasureEvalAlone_withNoReply() throws IOException {
        List<ProducerRecord<?, ?>> sent = recoverRetentionRequest(0, new RetentionRequestFailedException(
                Map.of(), new ReportDataDeletionException(3, new DatabaseThrottledException(10, null))));

        assertEquals(1, sent.size());
        assertEquals(Topics.RETENTION_CHECK_REQUESTED_RETRY, sent.get(0).topic());
        assertAddressedToMeasureEval(sent.get(0));
    }

    @Test
    void retentionRequestOutOfRetries_isAnsweredForEveryReport_beforeItIsMovedToError() throws IOException {
        List<ProducerRecord<?, ?>> sent = recoverRetentionRequest(2, new RetentionRequestFailedException(
                Map.of(), new ReportDataDeletionException(3, new DatabaseThrottledException(10, null))));

        assertEquals(List.of(Topics.RETENTION_CHECK_COMPLETE, Topics.RETENTION_CHECK_REQUESTED_ERROR),
                sent.stream().map(ProducerRecord::topic).toList());
        RetentionCheckComplete reply = (RetentionCheckComplete) sent.get(0).value();
        assertEquals("MeasureEval", reply.getServiceName());
        assertEquals(scheduledRequest(Topics.RETENTION_CHECK_REQUESTED).getReports().size(), reply.getReports().size());
        for (RetentionReportResult result : reply.getReports()) {
            assertEquals("Deleting the report's stored resources failed: DatabaseThrottledException",
                    result.getErrorMessage());
        }
        assertAddressedToMeasureEval(sent.get(1));
    }

    /** LEGLINK-1949: more than one record per poll on a -Retry listener makes the container reject async acks. */
    @Test
    @SuppressWarnings("unchecked")
    void onlyRetryContainers_pollOneRecordAtATime() {
        KafkaConfig config = new KafkaConfig();
        ConsumerFactory<String, Object> consumerFactory = mock(ConsumerFactory.class);
        DefaultErrorHandler errorHandler = new DefaultErrorHandler();

        assertEquals("1", maxPollRecords(config.retryListenerContainerFactory(consumerFactory, errorHandler)));
        assertNull(maxPollRecords(config.manualAckListenerContainerFactory(consumerFactory, errorHandler, null)));
    }

    private static String maxPollRecords(ConcurrentKafkaListenerContainerFactory<?, ?> factory) {
        return factory.createContainer("topic").getContainerProperties().getKafkaConsumerProperties()
                .getProperty(ConsumerConfig.MAX_POLL_RECORDS_CONFIG);
    }
}
