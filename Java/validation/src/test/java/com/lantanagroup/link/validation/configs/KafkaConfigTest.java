package com.lantanagroup.link.validation.configs;

import ca.uhn.fhir.parser.DataFormatException;
import ca.uhn.fhir.rest.server.exceptions.InternalErrorException;
import ca.uhn.fhir.rest.server.exceptions.UnclassifiedServerFailureException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.MapperFeature;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.fasterxml.jackson.databind.SerializationFeature;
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
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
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
import org.mockito.InOrder;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.data.redis.RedisConnectionFailureException;
import org.springframework.http.converter.json.Jackson2ObjectMapperBuilder;
import org.springframework.kafka.config.ConcurrentKafkaListenerContainerFactory;
import org.springframework.kafka.core.ConsumerFactory;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.listener.DefaultErrorHandler;
import org.springframework.kafka.retrytopic.RetryTopicHeaders;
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
import java.util.concurrent.ExecutionException;
import java.util.function.BiConsumer;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.inOrder;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.times;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

class KafkaConfigTest {

    // ---- isNonRetryable: poison classification used by the retry destination resolver ------------
    //
    // These exercise the SHARED classifier against the SERVICE'S OWN production poison set
    // (KafkaConfig.NON_RETRYABLE) — not a local copy — so adding/removing a type in production, or a
    // change to the cause-chain walk, is caught here rather than passing against a stale duplicate.

    private static boolean isNonRetryable(Throwable t) {
        return RetryTopicRecovererFactory.isNonRetryable(t, KafkaConfig.NON_RETRYABLE);
    }

    @Test
    void validationException_isNonRetryable() {
        assertTrue(isNonRetryable(new ValidationException("invalid message")));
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
        Throwable nested = new RuntimeException("wrapper",
                new IllegalStateException("middle", new DataFormatException("bad fhir")));
        assertTrue(isNonRetryable(nested));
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
    void databaseDown_isRetryable() {
        assertFalse(isNonRetryable(new DataAccessResourceFailureException("database unavailable")));
    }

    @Test
    void terminologyServiceOutage_isRetryable() {
        // The LEGLINK-649 incident exception: HAPI wraps a terminology-service 503 ("no healthy
        // upstream") in InternalErrorException during bundle validation. It is a transient infra
        // outage and must be retried, not dead-lettered.
        assertFalse(isNonRetryable(terminologyOutageException()));
    }

    @Test
    void nullThrowable_isRetryable() {
        assertFalse(isNonRetryable(null));
    }

    private static InternalErrorException terminologyOutageException() {
        return new InternalErrorException("HAPI-2246: java.util.concurrent.ExecutionException",
                new ExecutionException(new UnclassifiedServerFailureException(
                        503, "HTTP 503 Service Unavailable: no healthy upstream")));
    }

    // ---- Destination resolver: drive the REAL RetryTopicRecovererFactory.create() wiring and assert
    //      which topic a failed record is routed to. Covers every resolver branch (disable / poison /
    //      exhausted -> -Error; transient with attempts remaining -> -Retry), using the production set.

    private static ConsumerRecord<String, String> record() {
        return new ConsumerRecord<>(Topics.READY_FOR_VALIDATION, 0, 0L, "key", "value");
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
        KafkaTemplate<Object, Object> template = accept(config, record, exception, null);
        ArgumentCaptor<ProducerRecord<Object, Object>> captor = ArgumentCaptor.forClass(ProducerRecord.class);
        verify(template).send(captor.capture());
        return captor.getValue().topic();
    }

    /**
     * Drives the production recoverer, including the dead-letter hook. {@code onDeadLetter} may be null,
     * which is how the topic-routing tests observe a recoverer with no status publisher.
     */
    @SuppressWarnings("unchecked")
    private static KafkaTemplate<Object, Object> accept(
            KafkaRetryConfig config,
            ConsumerRecord<String, String> record,
            Exception exception,
            BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter) {
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.completedFuture(null));

        RetryTopicRecoverer recoverer = RetryTopicRecovererFactory.create(
                template, Topics.READY_FOR_VALIDATION_RETRY, Topics.READY_FOR_VALIDATION_ERROR,
                config, KafkaConfig.NON_RETRYABLE, onDeadLetter);
        recoverer.accept(record, exception);
        return template;
    }

    @Test
    void transientFailure_withAttemptsRemaining_routesToRetry() {
        assertEquals(Topics.READY_FOR_VALIDATION_RETRY,
                routedTopic(retryConfig(3, false), record(), new RuntimeException("transient boom")));
    }

    @Test
    void terminologyServiceOutage_routesToRetry() {
        // The LEGLINK-649 incident: a terminology 503 mid-validation must land in -Retry so the
        // record is reprocessed once the service is back, instead of dead-lettering the patient.
        assertEquals(Topics.READY_FOR_VALIDATION_RETRY,
                routedTopic(retryConfig(3, false), record(), terminologyOutageException()));
    }

    @Test
    void poisonException_routesToError() {
        assertEquals(Topics.READY_FOR_VALIDATION_ERROR,
                routedTopic(retryConfig(3, false), record(), new ValidationException("invalid message")));
    }

    @Test
    void nestedPoisonException_routesToError() {
        // Poison buried in the cause chain must still dead-letter, not retry.
        Exception nested = new RuntimeException("wrapper",
                new IllegalStateException("middle", new DataFormatException("bad fhir")));
        assertEquals(Topics.READY_FOR_VALIDATION_ERROR, routedTopic(retryConfig(3, false), record(), nested));
    }

    @Test
    void disableRetryConsumer_routesToError_evenForTransient() {
        // disable-retry-consumer short-circuits everything straight to -Error.
        assertEquals(Topics.READY_FOR_VALIDATION_ERROR,
                routedTopic(retryConfig(3, true), record(), new RuntimeException("transient boom")));
    }

    @Test
    void exhaustedAttempts_routesToError() {
        // effectiveMaxAttempts = 3; a record already retried twice increments to attempt 3 == max.
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        assertEquals(Topics.READY_FOR_VALIDATION_ERROR,
                routedTopic(retryConfig(3, false), record, new RuntimeException("still failing")));
    }

    @Test
    void lastAttemptBeforeExhaustion_routesToRetry() {
        // Boundary: incremented attempt 2 < max 3 must still go to -Retry, not -Error.
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 1);
        assertEquals(Topics.READY_FOR_VALIDATION_RETRY,
                routedTopic(retryConfig(3, false), record, new RuntimeException("still failing")));
    }

    @Test
    @SuppressWarnings("unchecked")
    void transientFailure_doesNotPublishValidationStatus() {
        BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter = mock(BiConsumer.class);

        accept(retryConfig(3, false), record(), new RuntimeException("transient boom"), onDeadLetter);

        verify(onDeadLetter, never()).accept(any(), any());
    }

    @Test
    @SuppressWarnings("unchecked")
    void exhaustedAttempts_publishesValidationStatusOnceAfterTheErrorTopicSend() {
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter = mock(BiConsumer.class);
        RuntimeException failure = new RuntimeException("still failing");

        KafkaTemplate<Object, Object> template = accept(
                retryConfig(3, false), record, failure, onDeadLetter);

        InOrder order = inOrder(template, onDeadLetter);
        order.verify(template, times(1)).send(any(ProducerRecord.class));
        order.verify(onDeadLetter, times(1)).accept(record, failure);
    }

    @Test
    @SuppressWarnings("unchecked")
    void poisonException_publishesValidationStatusOnce() {
        BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter = mock(BiConsumer.class);

        accept(retryConfig(3, false), record(), new ValidationException("invalid message"), onDeadLetter);

        verify(onDeadLetter, times(1)).accept(any(), any());
    }

    // ---- Raw-byte serialization. A record that fails deserialization reaches the dead-letter publisher
    //      with its ORIGINAL byte[] payload rather than a bound type — there is nothing else to publish,
    //      the bytes are precisely what could not be parsed. Without a byte[] delegate the publication
    //      throws SerializationException, DefaultErrorHandler cannot recover the record, and the container
    //      redelivers it forever: the partition is blocked and every message behind it is stranded.

    @SuppressWarnings("unchecked")
    private static Serializer<Object> valueSerializer() {
        return (Serializer<Object>) new KafkaConfig().valueSerializer(new ObjectMapper());
    }

    @SuppressWarnings("unchecked")
    private static Serializer<Object> keySerializer() {
        return (Serializer<Object>) new KafkaConfig().keySerializer(new ObjectMapper());
    }

    @Test
    void valueSerializer_handlesRawBytes_soDeserializationFailuresCanBeDeadLettered() {
        byte[] unparseable = "{\"bundleId\":".getBytes(StandardCharsets.UTF_8);

        byte[] serialized = valueSerializer().serialize(Topics.READY_FOR_VALIDATION_ERROR, unparseable);

        assertArrayEquals(unparseable, serialized,
                "raw payload must pass through unchanged so the dead letter preserves the original bytes");
    }

    @Test
    void keySerializer_handlesRawBytes_soDeserializationFailuresCanBeDeadLettered() {
        byte[] unparseable = "{\"facilityId\":".getBytes(StandardCharsets.UTF_8);

        byte[] serialized = keySerializer().serialize(Topics.READY_FOR_VALIDATION_ERROR, unparseable);

        assertArrayEquals(unparseable, serialized,
                "raw key must pass through unchanged so a record with an unparseable key can be dead-lettered");
    }

    // ---- Retention (LEGLINK-1215). The request is read on three topics: the main one, -Retry after a failure of
    //      the whole request, and -Error. A topic with no deserializer registered falls through to the Void
    //      one and reads as null with no error, so each is checked against the request Report really writes:
    //      the fixtures shared with the .NET contract test, which are PascalCase.

    private static final Path RETENTION_FIXTURES = Path.of("..", "shared", "src", "test", "resources", "retention");

    private static final List<String> RETENTION_REQUEST_TOPICS = List.of(
            Topics.RETENTION_CHECK_REQUESTED,
            Topics.RETENTION_CHECK_REQUESTED_RETRY,
            Topics.RETENTION_CHECK_REQUESTED_ERROR);

    /** Configured as the service's ObjectMapper bean is by application.yml. */
    private static ObjectMapper serviceMapper() {
        return Jackson2ObjectMapperBuilder.json()
                .featuresToEnable(MapperFeature.ACCEPT_CASE_INSENSITIVE_PROPERTIES,
                        MapperFeature.ACCEPT_CASE_INSENSITIVE_ENUMS)
                .featuresToDisable(SerializationFeature.WRITE_DATES_AS_TIMESTAMPS)
                .build();
    }

    private static Object deserialize(Deserializer<?> deserializer, String topic, byte[] data) {
        RecordHeaders headers = new RecordHeaders();
        Object value = deserializer.deserialize(topic, headers, data);
        // ErrorHandlingDeserializer reports a failure in a header instead of throwing.
        assertFalse(headers.iterator().hasNext(), "deserialization failed on " + topic);
        return value;
    }

    @Test
    void valueDeserializer_readsTheRetentionRequestReportWrites_onEveryRetentionTopic() throws IOException {
        byte[] scheduled = Files.readAllBytes(RETENTION_FIXTURES.resolve("retention-check-requested-scheduled.json"));
        byte[] singleReport =
                Files.readAllBytes(RETENTION_FIXTURES.resolve("retention-check-requested-single-report.json"));
        Deserializer<?> deserializer = new KafkaConfig().valueDeserializer(serviceMapper());

        for (String topic : RETENTION_REQUEST_TOPICS) {
            RetentionCheckRequested request = (RetentionCheckRequested) deserialize(deserializer, topic, scheduled);
            assertTrue(request.getRetentionCleanupId() != null && !request.getRetentionCleanupId().isBlank(), topic);
            assertEquals(RetentionMode.SCRUB, request.getMode(), topic);
            assertFalse(request.getReports().isEmpty(), topic);
            assertTrue(request.getReports().get(0).getFacilityId() != null, topic);
            assertTrue(request.getReports().get(0).getReportScheduleId() != null, topic);

            RetentionCheckRequested purge = (RetentionCheckRequested) deserialize(deserializer, topic, singleReport);
            assertEquals(RetentionMode.PURGE, purge.getMode(), topic);
            assertEquals("Hospital1", purge.getReports().get(0).getFacilityId(), topic);
        }
    }

    @Test
    void keyDeserializer_readsTheRetentionCleanupId_onEveryRetentionTopic() {
        String cleanupId = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
        Deserializer<?> deserializer = new KafkaConfig().keyDeserializer(serviceMapper());

        for (String topic : RETENTION_REQUEST_TOPICS) {
            assertEquals(cleanupId,
                    deserialize(deserializer, topic, cleanupId.getBytes(StandardCharsets.UTF_8)), topic);
        }
    }

    @Test
    void valueSerializer_writesTheRetentionCompletion_asReportReadsIt() throws IOException {
        RetentionCheckComplete completion = RetentionCheckComplete.builder()
                .retentionCleanupId("6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34")
                .serviceName("Validation")
                .completedDateTime(OffsetDateTime.parse("2026-10-01T06:12:30Z"))
                .reports(List.of(RetentionReportResult.builder()
                        .reportScheduleId("0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803")
                        .status(RetentionResultStatus.FAILED)
                        .recordsAffected(7)
                        .errorMessage("Deleting the report's validation results failed: QueryTimeoutException")
                        .completedDateTime(OffsetDateTime.parse("2026-10-01T06:12:30Z"))
                        .build()))
                .build();
        @SuppressWarnings("unchecked")
        Serializer<Object> serializer = (Serializer<Object>) new KafkaConfig().valueSerializer(serviceMapper());

        JsonNode written = serviceMapper().readTree(serializer.serialize(Topics.RETENTION_CHECK_COMPLETE, completion));

        assertEquals("Validation", written.get("serviceName").asText());
        assertEquals("2026-10-01T06:12:30Z", written.get("completedDateTime").asText());
        JsonNode report = written.get("reports").get(0);
        // Strings, not numbers: Report's enum converter reads "Failed", and a timestamp array would not parse.
        assertEquals("Failed", report.get("status").asText());
        assertEquals(7, report.get("recordsAffected").asLong());
        assertEquals("2026-10-01T06:12:30Z", report.get("completedDateTime").asText());
        assertFalse(written.has("summary"), "a report-scoped participant sends reports, not a summary");
    }

    @Test
    void valueSerializer_writesTheRetentionRequest_soTheRecovererCanMoveItToRetryOrError() throws IOException {
        byte[] original = Files.readAllBytes(RETENTION_FIXTURES.resolve("retention-check-requested-scheduled.json"));
        Deserializer<?> deserializer = new KafkaConfig().valueDeserializer(serviceMapper());
        Object request = deserialize(deserializer, Topics.RETENTION_CHECK_REQUESTED, original);
        @SuppressWarnings("unchecked")
        Serializer<Object> serializer = (Serializer<Object>) new KafkaConfig().valueSerializer(serviceMapper());

        byte[] republished = serializer.serialize(Topics.RETENTION_CHECK_REQUESTED_RETRY, request);

        // What comes back off -Retry is the same request.
        assertEquals(request, deserialize(deserializer, Topics.RETENTION_CHECK_REQUESTED_RETRY, republished));
    }

    // ---- The reply for a dead-lettered retention request. It is sent before the request is published to
    //      -Error, so a request is never there unanswered (LEGLINK-1215).

    private static ConsumerRecord<String, Object> retentionRequestRecord() throws IOException {
        byte[] scheduled = Files.readAllBytes(RETENTION_FIXTURES.resolve("retention-check-requested-scheduled.json"));
        Object request = deserialize(
                new KafkaConfig().valueDeserializer(serviceMapper()), Topics.RETENTION_CHECK_REQUESTED, scheduled);
        return new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED, 0, 0L, "key", request);
    }

    /**
     * The production recoverer bean over a real {@link RetentionCompletionProducer}, with templates that record
     * the topic of everything sent, in order. The reply cannot be sent when {@code replyFails}.
     */
    private static ConsumerRecordRecoverer retentionRecoverer(List<String> sentTo, boolean replyFails) {
        return retentionRecoverer(sentTo, new ArrayList<>(), replyFails);
    }

    @SuppressWarnings("unchecked")
    private static ConsumerRecordRecoverer retentionRecoverer(
            List<String> sentTo, List<ProducerRecord<?, ?>> sent, boolean replyFails) {
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class))).thenAnswer(invocation -> {
            sentTo.add(((ProducerRecord<?, ?>) invocation.getArgument(0)).topic());
            sent.add(invocation.getArgument(0));
            return CompletableFuture.completedFuture(null);
        });

        KafkaTemplate<String, RetentionCheckComplete> replies = mock(KafkaTemplate.class);
        when(replies.send(any(ProducerRecord.class))).thenAnswer(invocation -> {
            if (replyFails) {
                return CompletableFuture.failedFuture(new RuntimeException("broker unavailable"));
            }
            sentTo.add(((ProducerRecord<?, ?>) invocation.getArgument(0)).topic());
            sent.add(invocation.getArgument(0));
            return CompletableFuture.completedFuture(null);
        });

        KafkaConfig config = new KafkaConfig();
        return config.retentionCheckRequestedRecoverer(
                template, retryConfig(3, false), config.retentionCompletionProducer(replies));
    }

    @Test
    void retentionRequest_thatCanNeverSucceed_isAnsweredBeforeItIsMovedToError() throws IOException {
        List<String> sentTo = new ArrayList<>();

        retentionRecoverer(sentTo, false)
                .accept(retentionRequestRecord(), new ValidationException("The retention request has no mode"));

        assertEquals(List.of(Topics.RETENTION_CHECK_COMPLETE, Topics.RETENTION_CHECK_REQUESTED_ERROR), sentTo);
    }

    @Test
    void retentionRequest_outOfRetries_isAnsweredBeforeItIsMovedToError() throws IOException {
        ConsumerRecord<String, Object> record = retentionRequestRecord();
        stampAttempts(record, 2);
        List<String> sentTo = new ArrayList<>();

        retentionRecoverer(sentTo, false).accept(record, new DataAccessResourceFailureException("database down"));

        assertEquals(List.of(Topics.RETENTION_CHECK_COMPLETE, Topics.RETENTION_CHECK_REQUESTED_ERROR), sentTo);
    }

    @Test
    void retentionRequest_whoseFailedReplyCannotBeSent_isNotMovedToError() throws IOException {
        List<String> sentTo = new ArrayList<>();
        ConsumerRecordRecoverer recoverer = retentionRecoverer(sentTo, true);
        ConsumerRecord<String, Object> record = retentionRequestRecord();

        // The recoverer throws, so the consumer does not acknowledge the request and it is delivered again.
        assertThrows(IllegalStateException.class,
                () -> recoverer.accept(record, new ValidationException("The retention request has no mode")));

        assertEquals(List.of(), sentTo, "a request must never be on -Error without its reply");
    }

    @Test
    void retentionRequest_thatWillBeRetried_isNotAnswered() throws IOException {
        List<String> sentTo = new ArrayList<>();

        retentionRecoverer(sentTo, false)
                .accept(retentionRequestRecord(), new DataAccessResourceFailureException("database down"));

        assertEquals(List.of(Topics.RETENTION_CHECK_REQUESTED_RETRY), sentTo);
    }

    // A request that fails as a whole reaches the recoverer wrapped, to carry what the attempt deleted. The
    // wrapper must not change where the request goes: that is still decided by what went wrong inside it.

    @Test
    void retentionRequest_thatFailedAsAWhole_isStillRetriedWhileAttemptsRemain() throws IOException {
        List<String> sentTo = new ArrayList<>();

        retentionRecoverer(sentTo, false).accept(retentionRequestRecord(), new RetentionRequestFailedException(
                Map.of(), new DataAccessResourceFailureException("database down")));

        assertEquals(List.of(Topics.RETENTION_CHECK_REQUESTED_RETRY), sentTo);
    }

    @Test
    void retentionRequest_thatFailedAsAWhole_isAnsweredAndMovedToErrorOnceAttemptsRunOut() throws IOException {
        ConsumerRecord<String, Object> record = retentionRequestRecord();
        stampAttempts(record, 2);
        List<String> sentTo = new ArrayList<>();

        retentionRecoverer(sentTo, false).accept(record, new RetentionRequestFailedException(
                Map.of(), new DataAccessResourceFailureException("database down")));

        assertEquals(List.of(Topics.RETENTION_CHECK_COMPLETE, Topics.RETENTION_CHECK_REQUESTED_ERROR), sentTo);
    }

    @Test
    void retentionRequest_isRetriedByValidationAlone() throws IOException {
        // Every participant reads -Retry, so a retry must not make the others clean up again (LEGLINK-1214).
        List<ProducerRecord<?, ?>> sent = new ArrayList<>();

        retentionRecoverer(new ArrayList<>(), sent, false)
                .accept(retentionRequestRecord(), new DataAccessResourceFailureException("database down"));

        assertAddressedToValidation(sent.get(0));
    }

    @Test
    void deadLetteredRetentionRequest_isAnsweredForEveryReport_andNamesValidation() throws IOException {
        ConsumerRecord<String, Object> record = retentionRequestRecord();
        stampAttempts(record, 2);
        List<ProducerRecord<?, ?>> sent = new ArrayList<>();

        retentionRecoverer(new ArrayList<>(), sent, false)
                .accept(record, new DataAccessResourceFailureException("database down"));

        RetentionCheckComplete reply = (RetentionCheckComplete) sent.get(0).value();
        assertEquals(((RetentionCheckRequested) record.value()).getReports().size(), reply.getReports().size());
        assertAddressedToValidation(sent.get(1));
    }

    private static void assertAddressedToValidation(ProducerRecord<?, ?> republished) {
        assertEquals(List.of("Validation"), ((RetentionCheckRequested) republished.value()).getParticipants());
        assertEquals("Validation",
                Headers.getString(republished.headers().lastHeader(Headers.EXCEPTION_SERVICE).value()));
    }

    /** LEGLINK-1949: more than one record per poll on a -Retry listener makes the container reject async acks. */
    @Test
    @SuppressWarnings("unchecked")
    void onlyRetryContainers_pollOneRecordAtATime() {
        KafkaConfig config = new KafkaConfig();
        ConsumerFactory<Object, Object> consumerFactory = mock(ConsumerFactory.class);
        DefaultErrorHandler errorHandler = new DefaultErrorHandler();

        assertEquals("1", maxPollRecords(config.retryListenerContainerFactory(consumerFactory, errorHandler)));
        assertNull(maxPollRecords(config.manualAckListenerContainerFactory(consumerFactory, errorHandler)));
    }

    private static String maxPollRecords(ConcurrentKafkaListenerContainerFactory<?, ?> factory) {
        return factory.createContainer("topic").getContainerProperties().getKafkaConsumerProperties()
                .getProperty(ConsumerConfig.MAX_POLL_RECORDS_CONFIG);
    }
}
