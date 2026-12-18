package com.lantanagroup.link.measureeval.configs;

import ch.qos.logback.classic.Level;
import ch.qos.logback.classic.Logger;
import ch.qos.logback.classic.spi.ILoggingEvent;
import ch.qos.logback.core.read.ListAppender;
import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.RetryTopicRecoverer;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.Node;
import org.apache.kafka.common.PartitionInfo;
import org.apache.kafka.common.header.Header;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.slf4j.LoggerFactory;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.retrytopic.RetryTopicHeaders;

import java.math.BigInteger;
import java.nio.ByteBuffer;
import java.time.Duration;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CompletableFuture;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.*;

/**
 * Everything the recoverer derives from its routing decision — the topic, the log line, and the retry
 * headers — must agree with each other.
 *
 * <p>{@link RetryTopicRecoverer} emits the log and stamps the headers, but the destination is chosen by
 * the resolver built in {@link RetryTopicRecovererFactory}, which considers three reasons to
 * dead-letter: retries disabled, poison exception, attempts exhausted. Anything derived from only one of
 * those three describes a retry that never happens for the other two.</p>
 *
 * <p>These tests drive the real production wiring and assert the log and the published headers against
 * the topic the record actually went to, so the three can never drift apart again.</p>
 */
class RetryTopicRecovererDecisionTest {

    private static final String RETRY_TOPIC = "ResourcesNormalized-Retry";
    private static final String ERROR_TOPIC = "ResourcesNormalized-Error";

    private Logger recovererLogger;
    private ListAppender<ILoggingEvent> appender;
    private Level originalLevel;

    @BeforeEach
    void attachAppender() {
        recovererLogger = (Logger) LoggerFactory.getLogger(RetryTopicRecoverer.class);
        originalLevel = recovererLogger.getLevel();
        recovererLogger.setLevel(Level.TRACE);
        appender = new ListAppender<>();
        appender.start();
        recovererLogger.addAppender(appender);
    }

    @AfterEach
    void detachAppender() {
        recovererLogger.detachAppender(appender);
        appender.stop();
        recovererLogger.setLevel(originalLevel);
    }

    /** What the recoverer did with a record: what it published, and what it said about it. */
    private record Outcome(ProducerRecord<Object, Object> published, ILoggingEvent log) {
        String topic() {
            return published.topic();
        }

        String message() {
            return log.getFormattedMessage();
        }

        Header header(String name) {
            return published.headers().lastHeader(name);
        }
    }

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
     * Drives a failed record through the real {@link RetryTopicRecovererFactory#create} wiring with the
     * production poison set, and captures both the topic the resolver published to and the single log
     * line the recoverer emitted.
     */
    @SuppressWarnings("unchecked")
    private Outcome run(KafkaRetryConfig config, ConsumerRecord<String, String> record, Exception exception) {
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

        assertEquals(1, appender.list.size(),
                "recoverer must emit exactly one log line per failure, got: " + appender.list);
        return new Outcome(captor.getValue(), appender.list.get(0));
    }

    @Test
    void poisonException_isNotLoggedAsARetry() {
        Outcome outcome = run(retryConfig(3, false), record(), new ValidationException("Query Type is null."));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: poison must route to -Error");
        assertFalse(outcome.message().contains("Retry attempt"),
                "record was dead-lettered but logged as a retry: " + outcome.message());
        assertEquals(Level.WARN, outcome.log().getLevel(),
                "dead-lettering must be logged at WARN, not buried at INFO: " + outcome.message());
    }

    @Test
    void disabledRetryConsumer_isNotLoggedAsARetry() {
        Outcome outcome = run(retryConfig(3, true), record(), new RuntimeException("transient boom"));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: disabled retries must route to -Error");
        assertFalse(outcome.message().contains("Retry attempt"),
                "record was dead-lettered but logged as a retry: " + outcome.message());
        assertEquals(Level.WARN, outcome.log().getLevel(),
                "dead-lettering must be logged at WARN, not buried at INFO: " + outcome.message());
    }

    @Test
    void exhaustedAttempts_isLoggedAsADeadLetter() {
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);

        Outcome outcome = run(retryConfig(3, false), record, new RuntimeException("still failing"));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: exhausted attempts must route to -Error");
        assertFalse(outcome.message().contains("Retry attempt"),
                "record was dead-lettered but logged as a retry: " + outcome.message());
        assertEquals(Level.WARN, outcome.log().getLevel(),
                "dead-lettering must be logged at WARN: " + outcome.message());
    }

    @Test
    void retryKeepsTheSameKeyAndFullValueAndDoesNotRepublishToTheMainTopic() {
        ConsumerRecord<String, String> record = new ConsumerRecord<>(
                "ResourcesNormalized", 2, 9L, "fac:pat", "{\"facilityId\":\"fac\",\"patientId\":\"pat\"}");

        Outcome outcome = run(retryConfig(3, false), record, new RuntimeException("transient boom"));

        assertEquals(RETRY_TOPIC, outcome.topic());
        assertNotEquals(record.topic(), outcome.topic());
        assertEquals("fac:pat", outcome.published().key());
        assertEquals(record.value(), outcome.published().value());
        assertEquals(2, outcome.published().partition());
    }

    @Test
    void transientFailure_withAttemptsRemaining_isLoggedAsARetry() {
        Outcome outcome = run(retryConfig(3, false), record(), new RuntimeException("transient boom"));

        assertEquals(RETRY_TOPIC, outcome.topic(), "precondition: transient failure must route to -Retry");
        assertTrue(outcome.message().contains("Retry attempt"),
                "record was retried but not logged as a retry: " + outcome.message());
    }

    // ---- Backoff-timestamp header. It is a due-time: "do not deliver before this instant", read by the
    //      backoff-aware -Retry listener. A record going to -Error will never be delivered again, so a
    //      due-time on it describes a retry that was never scheduled. Nothing reads it there today, which
    //      is exactly why it is worth pinning: dead-letter replay tooling would find headers implying a
    //      pending retry on records that are finished.

    @Test
    void retriedRecord_carriesBackoffDueTime() {
        Outcome outcome = run(retryConfig(3, false), record(), new RuntimeException("transient boom"));

        assertEquals(RETRY_TOPIC, outcome.topic(), "precondition: transient failure must route to -Retry");
        Header backoff = outcome.header(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP);
        assertNotNull(backoff, "a record that will be retried must carry the due-time the listener waits on");
        assertTrue(new BigInteger(backoff.value()).longValue() >= System.currentTimeMillis() - 1_000L,
                "due-time must be in the future, not a stale instant");
    }

    @Test
    void poisonRecord_carriesNoBackoffDueTime() {
        Outcome outcome = run(retryConfig(3, false), record(), new ValidationException("Query Type is null."));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: poison must route to -Error");
        assertNull(outcome.header(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP),
                "a dead-lettered record must not advertise a due-time for a retry that will never happen");
    }

    @Test
    void exhaustedRecord_carriesNoBackoffDueTime() {
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);

        Outcome outcome = run(retryConfig(3, false), record, new RuntimeException("still failing"));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: exhausted attempts must route to -Error");
        assertNull(outcome.header(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP),
                "a dead-lettered record must not advertise a due-time for a retry that will never happen");
    }

    @Test
    void exhaustedRecord_dropsTheDueTimeLeftByItsPreviousRetry() {
        // The realistic path: this record retried before, so it arrives carrying the due-time stamped on
        // the last hop. Not stamping a new one is not enough — the stale one must be cleared.
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        record.headers().add(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP,
                BigInteger.valueOf(System.currentTimeMillis() + 60_000L).toByteArray());

        Outcome outcome = run(retryConfig(3, false), record, new RuntimeException("still failing"));

        assertEquals(ERROR_TOPIC, outcome.topic(), "precondition: exhausted attempts must route to -Error");
        assertNull(outcome.header(RetryTopicHeaders.DEFAULT_HEADER_BACKOFF_TIMESTAMP),
                "the due-time from the previous retry must be removed, not carried onto the dead letter");
    }

    @Test
    void deadLetteredRecord_stillRecordsHowManyAttemptsItGot() {
        // attempts is history, not a promise — it stays, so a dead letter says how many times it ran.
        Outcome outcome = run(retryConfig(3, false), record(), new ValidationException("Query Type is null."));

        Header attempts = outcome.header(RetryTopicHeaders.DEFAULT_HEADER_ATTEMPTS);
        assertNotNull(attempts, "attempts must survive onto the dead letter");
        assertEquals(1, ByteBuffer.wrap(attempts.value()).getInt(),
                "poison failed once and was never retried, so it must record exactly one attempt");
    }

    // ---- Terminal-failure hook. A record routed to -Error is finished — it will never be redelivered —
    //      so this is the one moment its resources (e.g. the cached FHIR bundle) may be released. The
    //      hook must fire exactly on dead-letter decisions, only after the dead letter is durably
    //      published, and must never turn a completed recovery back into a failure.

    /** Drives the record through the 6-arg factory wiring, recording publish/hook ordering. */
    @SuppressWarnings("unchecked")
    private void runWithHook(KafkaRetryConfig config, ConsumerRecord<String, String> record,
                             Exception exception,
                             java.util.function.BiConsumer<ConsumerRecord<?, ?>, Exception> onDeadLetter,
                             List<String> events) {
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class))).thenAnswer(invocation -> {
            events.add("published");
            return CompletableFuture.completedFuture(null);
        });

        RetryTopicRecoverer recoverer = RetryTopicRecovererFactory.create(
                template, RETRY_TOPIC, ERROR_TOPIC, config, KafkaConfig.NON_RETRYABLE, onDeadLetter);
        recoverer.accept(record, exception);
    }

    @Test
    void terminalHook_firesForPoison_afterTheDeadLetterIsPublished() {
        List<String> events = new java.util.ArrayList<>();

        runWithHook(retryConfig(3, false), record(), new ValidationException("Query Type is null."),
                (r, e) -> events.add("hook"), events);

        assertEquals(List.of("published", "hook"), events,
                "the hook releases resources the record still needs until it is durably dead-lettered, "
                        + "so it must run exactly once, after the publish");
    }

    @Test
    void terminalHook_firesForExhaustedAttempts() {
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        List<String> events = new java.util.ArrayList<>();

        runWithHook(retryConfig(3, false), record, new RuntimeException("still failing"),
                (r, e) -> events.add("hook"), events);

        assertEquals(List.of("published", "hook"), events);
    }

    @Test
    void terminalHook_doesNotFireForARetriedRecord() {
        List<String> events = new java.util.ArrayList<>();

        runWithHook(retryConfig(3, false), record(), new RuntimeException("transient boom"),
                (r, e) -> events.add("hook"), events);

        assertEquals(List.of("published"), events,
                "a record routed to -Retry will be redelivered and still needs its resources — "
                        + "the hook must not fire");
    }

    /** Drives a record through the REAL KafkaConfig recoverer bean, so the wiring itself is pinned. */
    @SuppressWarnings("unchecked")
    private void runThroughKafkaConfig(ConsumerRecord<String, Object> record, Exception exception,
                                       com.lantanagroup.link.measureeval.services.RedisResourceService redis) {
        KafkaTemplate<String, com.lantanagroup.link.measureeval.records.ResourcesNormalized> template =
                mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.completedFuture(null));

        var recoverer = new KafkaConfig().resourceNormalizedRecoverer(
                template, retryConfig(3, false),
                new com.lantanagroup.link.measureeval.services.ResourceCacheCleanup(redis, null),
                mock(com.lantanagroup.link.measureeval.services.ReportStatusUpdatedProducer.class));
        recoverer.accept(record, exception);
    }

    private static ConsumerRecord<String, Object> resourceRecord(String cacheKey) {
        var value = new com.lantanagroup.link.measureeval.records.ResourcesNormalized();
        value.setCacheKey(cacheKey);
        // CacheType deliberately not set: ignored since LEGLINK-1279, cleanup covers both stores.
        return new ConsumerRecord<>("ResourcesNormalized", 0, 0L, "key", value);
    }

    @Test
    void kafkaConfigHook_cleansTheResourceCache_whenARecordIsDeadLettered() {
        var redis = mock(com.lantanagroup.link.measureeval.services.RedisResourceService.class);

        runThroughKafkaConfig(resourceRecord("corr-1"), new ValidationException("poison"), redis);

        verify(redis).cleanup("corr-1");
    }

    @Test
    void kafkaConfigHook_skipsCleanup_whenADeadLetteredValueIsNotAResourceRecord() {
        // The other side of the hook's instanceof guard: a terminal record whose value never
        // deserialized into a resource record (e.g. container-thread poison republished as raw
        // content) has no cache key to read - the hook must skip, not throw, and leave whatever
        // the record left behind to the cache expiration policy.
        var redis = mock(com.lantanagroup.link.measureeval.services.RedisResourceService.class);

        assertDoesNotThrow(() -> runThroughKafkaConfig(
                new ConsumerRecord<>("ResourcesNormalized", 0, 0L, "key", "raw non-record value"),
                new ValidationException("poison"), redis));

        verifyNoInteractions(redis);
    }

    @Test
    void kafkaConfigHook_leavesTheResourceCache_whenARecordIsRetried() {
        var redis = mock(com.lantanagroup.link.measureeval.services.RedisResourceService.class);

        runThroughKafkaConfig(resourceRecord("corr-1"), new RuntimeException("transient boom"), redis);

        verify(redis, never()).cleanup(anyString());
    }

    @Test
    void failedDeadLetterPublish_propagates_andTheHookDoesNotFire() {
        // The recoverer must await the send result. If accept() returned after merely enqueueing the
        // send, a broker failure would be invisible: the async consumer would ack the source record
        // (losing it - neither retried nor dead-lettered) and the hook would release resources for a
        // dead letter that never landed.
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.failedFuture(new RuntimeException("broker unavailable")));

        List<String> events = new java.util.ArrayList<>();
        RetryTopicRecoverer recoverer = RetryTopicRecovererFactory.create(
                template, RETRY_TOPIC, ERROR_TOPIC, retryConfig(3, false), KafkaConfig.NON_RETRYABLE,
                (r, e) -> events.add("hook"));

        assertThrows(Exception.class,
                () -> recoverer.accept(record(), new ValidationException("poison")),
                "a failed dead-letter publish must propagate so the source offset stays uncommitted");
        assertEquals(List.of(), events,
                "resources must not be released for a dead letter that was never published");
    }

    @Test
    void terminalHook_throwing_doesNotFailTheRecovery() {
        List<String> events = new java.util.ArrayList<>();

        // The dead letter is already published when the hook runs; a hook failure must not propagate,
        // or the offset stays uncommitted and the record is redelivered into a duplicate dead letter.
        assertDoesNotThrow(() -> runWithHook(
                retryConfig(3, false), record(), new ValidationException("Query Type is null."),
                (r, e) -> { throw new RuntimeException("hook failed"); }, events));

        assertEquals(List.of("published"), events);
    }

    // ---- The before-dead-letter hook: for work a record must never be dead-lettered without, such as a
    //      reply its sender is waiting for. It runs before the publish, and its failure stops the publish.

    /** The 7-arg factory wiring with both hooks, recording the order of what happens. */
    @SuppressWarnings("unchecked")
    private static RetryTopicRecoverer recovererWithBothHooks(
            KafkaRetryConfig config,
            java.util.function.BiConsumer<ConsumerRecord<?, ?>, Exception> beforeDeadLetter,
            boolean publishFails,
            List<String> events) {
        KafkaTemplate<Object, Object> template = mock(KafkaTemplate.class);
        when(template.partitionsFor(anyString())).thenAnswer(invocation ->
                List.of(new PartitionInfo(invocation.getArgument(0), 0, null, new Node[0], new Node[0])));
        when(template.send(any(ProducerRecord.class))).thenAnswer(invocation -> {
            if (publishFails) {
                return CompletableFuture.failedFuture(new RuntimeException("broker unavailable"));
            }
            events.add("published");
            return CompletableFuture.completedFuture(null);
        });

        return RetryTopicRecovererFactory.create(
                template, RETRY_TOPIC, ERROR_TOPIC, config, KafkaConfig.NON_RETRYABLE,
                beforeDeadLetter, (r, e) -> events.add("after"));
    }

    @Test
    void beforeDeadLetterHook_firesForPoison_beforeTheDeadLetterIsPublished() {
        List<String> events = new java.util.ArrayList<>();

        recovererWithBothHooks(retryConfig(3, false), (r, e) -> events.add("before"), false, events)
                .accept(record(), new ValidationException("Query Type is null."));

        assertEquals(List.of("before", "published", "after"), events,
                "a record must never be on -Error without the work this hook does, so it runs first");
    }

    @Test
    void beforeDeadLetterHook_firesForExhaustedAttempts() {
        ConsumerRecord<String, String> record = record();
        stampAttempts(record, 2);
        List<String> events = new java.util.ArrayList<>();

        recovererWithBothHooks(retryConfig(3, false), (r, e) -> events.add("before"), false, events)
                .accept(record, new RuntimeException("still failing"));

        assertEquals(List.of("before", "published", "after"), events);
    }

    @Test
    void beforeDeadLetterHook_firesWhenRetriesAreDisabled() {
        List<String> events = new java.util.ArrayList<>();

        recovererWithBothHooks(retryConfig(3, true), (r, e) -> events.add("before"), false, events)
                .accept(record(), new RuntimeException("transient boom"));

        assertEquals(List.of("before", "published", "after"), events);
    }

    @Test
    void beforeDeadLetterHook_doesNotFireForARetriedRecord() {
        List<String> events = new java.util.ArrayList<>();

        recovererWithBothHooks(retryConfig(3, false), (r, e) -> events.add("before"), false, events)
                .accept(record(), new RuntimeException("transient boom"));

        assertEquals(List.of("published"), events,
                "a record routed to -Retry is not being dead-lettered — neither hook may fire");
    }

    @Test
    void beforeDeadLetterHook_throwing_propagates_andNothingIsDeadLettered() {
        List<String> events = new java.util.ArrayList<>();
        RetryTopicRecoverer recoverer = recovererWithBothHooks(retryConfig(3, false),
                (r, e) -> { throw new IllegalStateException("reply failed"); }, false, events);

        // Unlike the after-hook, this one must fail the recovery: the offset stays uncommitted and the
        // record is redelivered. Nothing was published, so that cannot produce a second dead letter.
        assertThrows(IllegalStateException.class,
                () -> recoverer.accept(record(), new ValidationException("poison")));
        assertEquals(List.of(), events, "the record must not be dead-lettered without the hook's work");
    }

    @Test
    void failedDeadLetterPublish_afterTheBeforeHook_propagates_soTheHookRunsAgainOnRedelivery() {
        List<String> events = new java.util.ArrayList<>();
        RetryTopicRecoverer recoverer = recovererWithBothHooks(retryConfig(3, false),
                (r, e) -> events.add("before"), true, events);

        assertThrows(Exception.class, () -> recoverer.accept(record(), new ValidationException("poison")));
        // The redelivered record comes back with the headers it was first delivered with.
        assertThrows(Exception.class, () -> recoverer.accept(record(), new ValidationException("poison")));

        assertEquals(List.of("before", "before"), events,
                "the hook must be safe to repeat: a failed publish redelivers the record and runs it again");
    }
}
