package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import com.lantanagroup.link.validation.exceptions.ReportResultsDeletionException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.mockito.ArgumentCaptor;
import org.mockito.Captor;
import org.mockito.Mock;
import org.mockito.junit.jupiter.MockitoExtension;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.transaction.CannotCreateTransactionException;

import java.sql.SQLTransientConnectionException;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.CancellationException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyList;
import static org.mockito.ArgumentMatchers.anyString;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

@ExtendWith(MockitoExtension.class)
class RetentionCheckRequestedConsumerTest {
    private static final String CLEANUP_ID = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
    private static final String FACILITY_ID = "Hospital1";
    private static final String FIRST_REPORT = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";
    private static final String SECOND_REPORT = "c3d94a17-5e2b-4f60-8d1a-9b7e2f4c6a05";
    private static final String THIRD_REPORT = "e1a7c9d4-3b52-4f18-a6e0-8d2f5b7c9a13";

    @Mock private ReportResultsDeletionService deletionService;
    @Mock private RetentionCompletionProducer completionProducer;
    @Mock private ConsumerRecordRecoverer recoverer;
    @Captor private ArgumentCaptor<List<RetentionReportResult>> results;

    private RetentionCheckRequestedConsumer consumer;

    @BeforeEach
    void setUp() {
        consumer = new RetentionCheckRequestedConsumer(deletionService, completionProducer, recoverer);
    }

    @Test
    void everyReportDeleted_repliesOnceListingEachWithItsCount() {
        when(deletionService.deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(12L);
        when(deletionService.deleteReportResults(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB)).thenReturn(0L);

        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertEquals(2, results.getValue().size());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.COMPLETED, 12);
        // Nothing left to delete is still a success: a report finished earlier answers Completed with 0.
        assertResult(results.getValue().get(1), SECOND_REPORT, RetentionResultStatus.COMPLETED, 0);
        assertNull(results.getValue().get(0).getErrorMessage());
    }

    @Test
    void reply_isKeyedToTheRequestsCleanupId() {
        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(completionProducer).send(org.mockito.ArgumentMatchers.eq(CLEANUP_ID), anyList());
    }

    @Test
    void purge_isPassedToTheDelete() {
        consumer.process(record(request(RetentionMode.PURGE, FIRST_REPORT)));

        verify(deletionService).deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.PURGE);
    }

    @Test
    void oneReportFails_theRestAreStillDeleted_andItIsReportedFailedWithItsCount() {
        when(deletionService.deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB)).thenReturn(4L);
        when(deletionService.deleteReportResults(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB))
                .thenThrow(new ReportResultsDeletionException(7,
                        new DataIntegrityViolationException("row for patient 12345 is referenced")));
        when(deletionService.deleteReportResults(FACILITY_ID, THIRD_REPORT, RetentionMode.SCRUB)).thenReturn(9L);

        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT, THIRD_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertEquals(3, results.getValue().size());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.COMPLETED, 4);
        assertResult(results.getValue().get(1), SECOND_REPORT, RetentionResultStatus.FAILED, 7);
        assertResult(results.getValue().get(2), THIRD_REPORT, RetentionResultStatus.COMPLETED, 9);
        // The type of the failure, and nothing the exception itself said.
        assertEquals("Deleting the report's validation results failed: DataIntegrityViolationException",
                results.getValue().get(1).getErrorMessage());
    }

    @Test
    void theOnlyReportFails_isStillAnsweredAtOnce_notRetried() {
        when(deletionService.deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new ReportResultsDeletionException(3, new DataIntegrityViolationException("blocked")));

        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(completionProducer).send(anyString(), results.capture());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.FAILED, 3);
    }

    @Test
    void reportThatCannotBeProcessed_isReportedFailedWithNothingDeleted() {
        when(deletionService.deleteReportResults(null, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new IllegalArgumentException("facilityId is required"));
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.getReports().get(0).setFacilityId(null);

        consumer.process(record(request));

        verify(completionProducer).send(anyString(), results.capture());
        assertResult(results.getValue().get(0), FIRST_REPORT, RetentionResultStatus.FAILED, 0);
        assertEquals("Processing the retention request failed: IllegalArgumentException",
                results.getValue().get(0).getErrorMessage());
    }

    @Test
    void databaseUnreachable_failsTheWholeRequestAtOnce_withNoReply() {
        ReportResultsDeletionException unreachable = new ReportResultsDeletionException(0,
                new CannotCreateTransactionException("Could not open JPA EntityManager for transaction",
                        new SQLTransientConnectionException("Connection is not available")));
        when(deletionService.deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(unreachable);

        RuntimeException thrown = assertThrows(RuntimeException.class,
                () -> consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT))));

        // Thrown, so the base class hands the request to the recoverer and it goes to -Retry.
        assertSame(unreachable, thrown);
        // The other reports would only wait out the same connection timeout.
        verify(deletionService, never()).deleteReportResults(FACILITY_ID, SECOND_REPORT, RetentionMode.SCRUB);
        verifyNoInteractions(completionProducer);
    }

    @Test
    void shutdown_stopsTheRequest_withNoReply() {
        when(deletionService.deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB))
                .thenThrow(new CancellationException("Interrupted while deleting from result"));

        assertThrows(CancellationException.class,
                () -> consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT, SECOND_REPORT))));

        verifyNoInteractions(completionProducer);
    }

    @Test
    void replyCannotBeSent_failsTheRequest_soItIsRetried() {
        doThrow(new IllegalStateException("Sending the retention completion failed"))
                .when(completionProducer).send(anyString(), anyList());

        assertThrows(IllegalStateException.class,
                () -> consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT))));
    }

    @Test
    void participantsNamingOtherServices_isIgnored_withNoReply() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of("MeasureEval", "DataAcquisition"));

        consumer.process(record(request));

        verifyNoInteractions(deletionService, completionProducer);
    }

    @Test
    void participantsNamingValidation_isProcessed_whateverTheCase() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of("MeasureEval", "validation"));

        consumer.process(record(request));

        verify(deletionService).deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB);
        verify(completionProducer).send(anyString(), anyList());
    }

    @Test
    void emptyParticipants_meansEveryParticipant() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT);
        request.setParticipants(List.of());

        consumer.process(record(request));

        verify(completionProducer).send(anyString(), anyList());
    }

    @Test
    void sameCleanupIdAgain_isProcessedAgain() {
        // Re-sends and retries reuse the cleanup id, so it is never a reason to skip a request.
        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));
        consumer.process(record(request(RetentionMode.SCRUB, FIRST_REPORT)));

        verify(deletionService, org.mockito.Mockito.times(2))
                .deleteReportResults(FACILITY_ID, FIRST_REPORT, RetentionMode.SCRUB);
        verify(completionProducer, org.mockito.Mockito.times(2)).send(anyString(), anyList());
    }

    @Test
    void reportWithNoId_isLeftOutOfTheReply() {
        RetentionCheckRequested request = request(RetentionMode.SCRUB, FIRST_REPORT, " ");

        consumer.process(record(request));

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
        assertThrows(ValidationException.class, () -> consumer.process(record(noMode)));
        assertThrows(ValidationException.class, () -> consumer.process(record(noReports)));
        assertThrows(ValidationException.class, () -> consumer.process(record(badId)));
        assertThrows(ValidationException.class, () -> consumer.process(record(null)));

        verifyNoInteractions(deletionService, completionProducer);
    }

    // ---- Acknowledging. A request that could not be moved to -Retry or -Error, which includes one whose
    //      all-Failed reply could not be sent, must stay unacknowledged so that it is delivered again.

    @Test
    void requestThatCouldNotBeRecovered_isNotAcknowledged() {
        Acknowledgment acknowledgment = mock(Acknowledgment.class);
        doThrow(new IllegalStateException("Sending the retention completion failed"))
                .when(recoverer).accept(any(), any());

        consumer.consume(record(request(null, FIRST_REPORT)), acknowledgment);
        consumer.close(); // waits for the request to finish

        verify(recoverer).accept(any(), any(ValidationException.class));
        verify(acknowledgment, never()).acknowledge();
    }

    @Test
    void requestThatWasRecovered_isAcknowledged() {
        Acknowledgment acknowledgment = mock(Acknowledgment.class);

        consumer.consume(record(request(null, FIRST_REPORT)), acknowledgment);
        consumer.close(); // waits for the request to finish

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
