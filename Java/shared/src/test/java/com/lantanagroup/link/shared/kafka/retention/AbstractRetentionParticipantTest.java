package com.lantanagroup.link.shared.kafka.retention;

import com.lantanagroup.link.shared.config.KafkaRetryConfig;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.mockito.ArgumentCaptor;
import org.mockito.Captor;
import org.mockito.InOrder;
import org.mockito.Mock;
import org.mockito.Spy;
import org.mockito.junit.jupiter.MockitoExtension;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.retrytopic.RetryTopicHeaders;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.transaction.CannotCreateTransactionException;

import java.nio.ByteBuffer;
import java.sql.SQLTransientConnectionException;
import java.time.Duration;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Set;
import java.util.concurrent.CancellationException;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertInstanceOf;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyList;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.inOrder;
import static org.mockito.Mockito.lenient;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

@ExtendWith(MockitoExtension.class)
class AbstractRetentionParticipantTest {
    private static final String CLEANUP_ID = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
    private static final String FACILITY_ID = "Hospital1";
    private static final String FIRST_REPORT = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";
    private static final String SECOND_REPORT = "c3d94a17-5e2b-4f60-8d1a-9b7e2f4c6a05";
    private static final String THIRD_REPORT = "e1a7c9d4-3b52-4f18-a6e0-8d2f5b7c9a13";

    private static final String SERVICE_NAME = "TestService";
    private static final String FAILURE_DESCRIPTION = "Deleting the report's test data failed";

    @Mock private Deletion deletion;
    @Spy private RetentionCompletionProducer completionProducer =
            new RetentionCompletionProducer(SERVICE_NAME, FAILURE_DESCRIPTION, null);
    @Mock private ConsumerRecordRecoverer recoverer;
    @Captor private ArgumentCaptor<List<RetentionReportResult>> results;

    private TestParticipant participant;

    @BeforeEach
    void setUp() {
        lenient().doNothing().when(completionProducer).send(any(), any());
        participant = new TestParticipant(deletion, completionProducer, recoverer);
    }

    private interface Deletion {
        long delete(String facilityId, String reportScheduleId, RetentionMode mode);
    }

    /** The least a service supplies: a delete, and which failures would stop every report. */
    private static class TestParticipant extends AbstractRetentionParticipant {
        private final Deletion deletion;

        TestParticipant(
                Deletion deletion, RetentionCompletionProducer completionProducer, ConsumerRecordRecoverer recoverer) {
            super(completionProducer, recoverer);
            this.deletion = deletion;
        }

        void consume(ConsumerRecord<String, RetentionCheckRequested> record, Acknowledgment acknowledgment) {
            doConsume(record, acknowledgment);
        }

        @Override
        protected long deleteReport(String facilityId, String reportScheduleId, RetentionMode mode) {
            return deletion.delete(facilityId, reportScheduleId, mode);
        }

        @Override
        protected boolean isRequestWideFailure(Throwable failure) {
            return causeChainContains(failure, Set.of(SQLTransientConnectionException.class));
        }
    }

    private void verifyNothingSent() {
        verify(completionProducer, never()).send(any(), any());
    }

    @Test
    void everyReportDeleted_repliesOnceListingEachWithItsCount() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(12L);
        when(deletion.delete(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB)).thenReturn(0L);

        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertEquals(2, results.getValue().size());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.COMPLETED, 12);
        // Nothing left to delete is still a success: a report finished earlier answers Completed with 0.
        assertResult(results.getValue().get(1), SECOND_REPORT, RetentionResultStatus.COMPLETED, 0);
        assertNull(results.getValue().get(0).getErrorMessage());
    }

    @Test
    void reply_isKeyedToTheRequestsCleanupId() {
        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(completionProducer).send(org.mockito.ArgumentMatchers.eq(CLEANUP_ID), anyList());
    }

    @Test
    void purge_isPassedToTheDelete() {
        participant.process(record(request(RetentionMode.PURGE, FIRST_REPORT)));

        verify(deletion).delete(FACILITY_ID, FIRST_REPORT, RetentionMode.PURGE);
    }

    @Test
    void oneReportFails_theRestAreStillDeleted_andItIsReportedFailedWithItsCount() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(4L);
        when(deletion.delete(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(7,
                        new DataIntegrityViolationException("row for patient 12345 is referenced")));
        when(deletion.delete(FACILITY_ID, THIRD_REPORT, RetentionMode.SCRUB)).thenReturn(9L);

        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT, THIRD_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertEquals(3, results.getValue().size());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.COMPLETED, 4);
        assertResult(results.getValue().get(1), SECOND_REPORT, RetentionResultStatus.FAILED, 7);
        assertResult(results.getValue().get(2), THIRD_REPORT, RetentionResultStatus.COMPLETED, 9);
        // The type of the failure, and nothing the exception itself said.
        assertEquals("Deleting the report's test data failed: DataIntegrityViolationException",
                results.getValue().get(1).getErrorMessage());
    }

    @Test
    void theOnlyReportFails_isStillAnsweredAtOnce_notRetried() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(3, new DataIntegrityViolationException("blocked")));

        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.FAILED, 3);
    }

    @Test
    void reportThatCannotBeProcessed_isReportedFailedWithNothingDeleted() {
        when(deletion.delete(null, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new IllegalArgumentException("facilityId is required"));
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.getReports().get(0).setFacilityId(null);

        participant.process(record(request));

        verify(completionProducer).send(anyString(), results.capture());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.FAILED, 0);
        assertEquals("Processing the retention request failed: IllegalArgumentException",
                results.getValue().get(0).getErrorMessage());
    }

    @Test
    void databaseUnreachable_failsTheWholeRequestAtOnce_withNoReply() {
        ReportDataDeletionException unreachable = new ReportDataDeletionException(0,
                new CannotCreateTransactionException("Could not open JPA EntityManager for transaction",
                        new SQLTransientConnectionException("Connection is not available")));
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(unreachable);

        RetentionRequestFailedException thrown = assertThrows(RetentionRequestFailedException.class,
                () -> participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT))));

        // Thrown, so the base class hands the request to the recoverer and it goes to -Retry.
        assertSame(unreachable, thrown.getCause());
        assertEquals(0, thrown.getRecordsDeleted(FIRST_REPORT));
        // The other reports would only wait out the same connection timeout.
        verify(deletion, never()).delete(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB);
        verifyNothingSent();
    }

    @Test
    void shutdown_stopsTheRequest_withNoReply() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new CancellationException("Interrupted while deleting from result"));

        RetentionRequestFailedException thrown = assertThrows(RetentionRequestFailedException.class,
                () -> participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT))));

        assertInstanceOf(CancellationException.class, thrown.getCause());
        verifyNothingSent();
    }

    @Test
    void replyCannotBeSent_failsTheRequest_soItIsRetried() {
        doThrow(new IllegalStateException("Sending the retention completion failed"))
                .when(completionProducer).send(anyString(), anyList());

        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(12L);

        RetentionRequestFailedException thrown = assertThrows(RetentionRequestFailedException.class,
                () -> participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT))));

        assertInstanceOf(IllegalStateException.class, thrown.getCause());
        // The rows are gone whether or not the reply got out, so the failure still says how many.
        assertEquals(12, thrown.getRecordsDeleted(FIRST_REPORT));
    }

    // ---- A request that fails as a whole after deleting something. The rows stay deleted, so the failure
    //      carries them, and the reply for a dead-lettered request reports them.

    private static ReportDataDeletionException connectionLostAfterDeleting(long rows) {
        return new ReportDataDeletionException(rows,
                new CannotCreateTransactionException("Could not open JPA EntityManager for transaction",
                        new SQLTransientConnectionException("Connection is not available")));
    }

    @Test
    void connectionLostAfterABatch_failsTheRequest_carryingWhatThisAttemptDeleted() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(5L);
        when(deletion.delete(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB))
                .thenThrow(connectionLostAfterDeleting(1000));

        RetentionRequestFailedException thrown = assertThrows(RetentionRequestFailedException.class,
                () -> participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT, THIRD_REPORT))));

        assertEquals(5, thrown.getRecordsDeleted(FIRST_REPORT), "a report finished before the failure");
        assertEquals(1000, thrown.getRecordsDeleted(SECOND_REPORT), "the batch committed before the connection dropped");
        assertEquals(0, thrown.getRecordsDeleted(THIRD_REPORT), "a report the attempt never reached");
        verifyNothingSent();
    }

    /**
     * The whole path, with the real recoverer and the real reply producer: the connection drops after a batch
     * commits, on the attempt that uses up the retries.
     */
    @Test
    @SuppressWarnings("unchecked")
    void connectionLostAfterABatch_onTheLastAttempt_isAnsweredWithWhatThatAttemptDeleted() {
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(5L);
        when(deletion.delete(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB))
                .thenThrow(connectionLostAfterDeleting(1000));

        KafkaTemplate<String, RetentionCheckComplete> replies = mock(KafkaTemplate.class);
        when(replies.send(any(ProducerRecord.class))).thenReturn(CompletableFuture.completedFuture(null));
        KafkaTemplate<Object, Object> deadLetters = mock(KafkaTemplate.class);
        when(deadLetters.send(any(ProducerRecord.class))).thenReturn(CompletableFuture.completedFuture(null));
        KafkaRetryConfig threeAttempts = new KafkaRetryConfig();
        threeAttempts.setConsumerRetryDuration(Collections.nCopies(2, Duration.ofSeconds(1)));

        RetentionCompletionProducer realProducer =
                new RetentionCompletionProducer(SERVICE_NAME, FAILURE_DESCRIPTION, replies);
        TestParticipant wired = new TestParticipant(deletion, realProducer, RetentionParticipantRecoverers.create(
                deadLetters, threeAttempts, Set.of(ValidationException.class), realProducer));
        ConsumerRecord<String, RetentionCheckRequested> lastAttempt =
                record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT, THIRD_REPORT));
        lastAttempt.headers().add(RetryTopicHeaders.DEFAULT_HEADER_ATTEMPTS,
                ByteBuffer.allocate(Integer.BYTES).putInt(2).array());
        Acknowledgment acknowledgment = mock(Acknowledgment.class);

        wired.consume(lastAttempt, acknowledgment);
        wired.close(); // waits for the request to finish

        ArgumentCaptor<ProducerRecord<String, RetentionCheckComplete>> reply =
                ArgumentCaptor.forClass(ProducerRecord.class);
        verify(replies).send(reply.capture());
        assertEquals(Topics.RETENTION_CHECK_COMPLETE, reply.getValue().topic());
        List<RetentionReportResult> reports = reply.getValue().value().getReports();
        assertEquals(3, reports.size());
        assertResult(reports.get(0), FIRST_REPORT, RetentionResultStatus.FAILED, 5);
        assertResult(reports.get(1), SECOND_REPORT, RetentionResultStatus.FAILED, 1000);
        assertResult(reports.get(2), THIRD_REPORT, RetentionResultStatus.FAILED, 0);
        for (RetentionReportResult report : reports) {
            assertEquals("Deleting the report's test data failed: CannotCreateTransactionException",
                    report.getErrorMessage());
        }

        ArgumentCaptor<ProducerRecord<Object, Object>> deadLetter = ArgumentCaptor.forClass(ProducerRecord.class);
        verify(deadLetters).send(deadLetter.capture());
        assertEquals(Topics.RETENTION_CHECK_REQUESTED_ERROR, deadLetter.getValue().topic());
        verify(acknowledgment).acknowledge();
    }

    @Test
    void participantsNamingOtherServices_isIgnored_withNoReply() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of("MeasureEval", "DataAcquisition"));

        participant.process(record(request));

        verifyNoInteractions(deletion);
        verifyNothingSent();
    }

    @Test
    void participantsNamingThisService_isProcessed_whateverTheCase() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of("MeasureEval", "testservice"));

        participant.process(record(request));

        verify(deletion).delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB);
        verify(completionProducer).send(anyString(), anyList());
    }

    @Test
    void retryThatAnotherServiceAskedFor_isIgnored_withNoReply() {
        // Its participants were never narrowed, so only the header says whose retry it is.
        participant.process(retry(request(RetentionMode.SCRUB, FIRST_REPORT), "Validation"));
        participant.process(retry(null, "Validation"));

        verifyNoInteractions(deletion);
        verifyNothingSent();
    }

    @Test
    void retryThatThisServiceAskedFor_isProcessed() {
        participant.process(retry(request(RetentionMode.SCRUB, FIRST_REPORT), SERVICE_NAME));

        verify(deletion).delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB);
        verify(completionProducer).send(anyString(), anyList());
    }

    private static ConsumerRecord<String, RetentionCheckRequested> retry(
            RetentionCheckRequested request, String exceptionService) {
        ConsumerRecord<String, RetentionCheckRequested> record =
                new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED_RETRY, 0, 0L, CLEANUP_ID, request);
        record.headers().add(Headers.EXCEPTION_SERVICE, Headers.getBytes(exceptionService));
        return record;
    }

    @Test
    void emptyParticipants_meansEveryParticipant() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of());

        participant.process(record(request));

        verify(completionProducer).send(anyString(), anyList());
    }

    @Test
    void sameCleanupIdAgain_isProcessedAgain() {
        // Re-sends and retries reuse the cleanup id, so it is never a reason to skip a request.
        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));
        participant.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(deletion, org.mockito.Mockito.times(2))
                .delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB);
        verify(completionProducer, org.mockito.Mockito.times(2)).send(anyString(), anyList());
    }

    @Test
    void reportWithNoId_isLeftOutOfTheReply() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT, " ");

        participant.process(record(request));

        verify(completionProducer).send(anyString(), results.capture());
        assertEquals(1, results.getValue().size());
        assertEquals(FIRST_REPORT, results.getValue().get(0).getReportScheduleId());
    }

    @Test
    void requestThatCanNeverSucceed_isRejectedBeforeAnythingIsDeleted() {
        RetentionCheckRequested noMode = request(null, FIRST_REPORT);
        RetentionCheckRequested noReports = request(RetentionMode.SCRUB);
        RetentionCheckRequested badId = request(RetentionMode.SCRUB, FIRST_REPORT);
        badId.setRetentionCleanupId("not-a-uuid");

        // ValidationException is in the recoverer's non-retryable set, so these go straight to -Error.
        assertThrows(ValidationException.class, () -> participant.process(record(noMode)));
        assertThrows(ValidationException.class, () -> participant.process(record(noReports)));
        assertThrows(ValidationException.class, () -> participant.process(record(badId)));
        assertThrows(ValidationException.class, () -> participant.process(record(null)));

        verifyNoInteractions(deletion);
        verifyNothingSent();
    }

    // ---- Acknowledging. A request that could not be moved to -Retry or -Error, which includes one whose
    //      all-Failed reply could not be sent, must stay unacknowledged so that it is delivered again.

    @Test
    void longRequest_doesNotHoldUpTheListener_andIsAcknowledgedOnlyAfterTheReply() throws InterruptedException {
        // The listener thread goes back to polling at once, so no request can outlast the consumer's poll interval.
        CountDownLatch deleting = new CountDownLatch(1);
        CountDownLatch finish = new CountDownLatch(1);
        when(deletion.delete(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenAnswer(invocation -> {
            deleting.countDown();
            finish.await();
            return 1L;
        });
        Acknowledgment acknowledgment = mock(Acknowledgment.class);

        participant.consume(record(request(RetentionMode.SCRUB, FIRST_REPORT)), acknowledgment);

        assertTrue(deleting.await(10, TimeUnit.SECONDS));
        verifyNothingSent();
        verify(acknowledgment, never()).acknowledge();

        finish.countDown();
        participant.close(); // waits for the request to finish
        InOrder order = inOrder(completionProducer, acknowledgment);
        order.verify(completionProducer).send(anyString(), anyList());
        order.verify(acknowledgment).acknowledge();
    }

    @Test
    void requestThatCouldNotBeRecovered_isNotAcknowledged() {
        Acknowledgment acknowledgment = mock(Acknowledgment.class);
        doThrow(new IllegalStateException("Sending the retention completion failed"))
                .when(recoverer).accept(any(), any());

        participant.consume(record(request(null, FIRST_REPORT)), acknowledgment);
        participant.close(); // waits for the request to finish

        verify(recoverer).accept(any(), any(ValidationException.class));
        verify(acknowledgment, never()).acknowledge();
    }

    @Test
    void requestThatWasRecovered_isAcknowledged() {
        Acknowledgment acknowledgment = mock(Acknowledgment.class);

        participant.consume(record(request(null, FIRST_REPORT)), acknowledgment);
        participant.close(); // waits for the request to finish

        verify(recoverer).accept(any(), any(ValidationException.class));
        verify(acknowledgment).acknowledge();
    }

    private static void assertResult(
            RetentionReportResult result, String reportId, RetentionResultStatus status, long recordsAffected) {
        assertEquals(reportId, result.getReportScheduleId());
        assertEquals(status, result.getStatus());
        assertEquals(recordsAffected, result.getRecordsAffected());
        assertFalse(result.getCompletedDateTime() == null, "every result says when it finished");
    }

    private static RetentionCheckRequested request(RetentionMode mode, String... reportIds) {
        List<RetentionReport> reports = new ArrayList<>();
        for (String reportId : reportIds) {
            reports.add(RetentionReport.builder().facilityId(FACILITY_ID).reportScheduleId(reportId).build());
        }
        return RetentionCheckRequested.builder()
                .retentionCleanupId(CLEANUP_ID)
                .mode(mode)
                .reports(reports)
                .build();
    }

    private static ConsumerRecord<String, RetentionCheckRequested> record(RetentionCheckRequested request) {
        return new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED, 0, 0L, CLEANUP_ID, request);
    }
}
