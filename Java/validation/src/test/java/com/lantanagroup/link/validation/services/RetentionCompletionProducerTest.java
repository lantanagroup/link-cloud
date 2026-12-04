package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import com.lantanagroup.link.validation.exceptions.ReportResultsDeletionException;
import com.lantanagroup.link.validation.exceptions.RetentionRequestFailedException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.mockito.ArgumentCaptor;
import org.mockito.Captor;
import org.mockito.Mock;
import org.mockito.junit.jupiter.MockitoExtension;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.transaction.CannotCreateTransactionException;

import java.time.ZoneOffset;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.TimeoutException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

@ExtendWith(MockitoExtension.class)
class RetentionCompletionProducerTest {
    private static final String CLEANUP_ID = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
    private static final String FIRST_REPORT = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";
    private static final String SECOND_REPORT = "c3d94a17-5e2b-4f60-8d1a-9b7e2f4c6a05";

    @Mock private KafkaTemplate<String, RetentionCheckComplete> template;
    @Captor private ArgumentCaptor<ProducerRecord<String, RetentionCheckComplete>> sent;

    private RetentionCompletionProducer producer;

    @BeforeEach
    void setUp() {
        producer = new RetentionCompletionProducer(template);
    }

    @Test
    void send_writesOneCompletionKeyedByTheCleanupId() {
        acknowledgeSends();
        List<RetentionReportResult> reports = List.of(RetentionCompletionProducer.completed(FIRST_REPORT, 12));

        producer.send(CLEANUP_ID, reports);

        verify(template).send(sent.capture());
        assertEquals(Topics.RETENTION_CHECK_COMPLETE, sent.getValue().topic());
        assertEquals(CLEANUP_ID, sent.getValue().key());
        RetentionCheckComplete completion = sent.getValue().value();
        assertEquals(CLEANUP_ID, completion.getRetentionCleanupId());
        // Report's default Retention:Participants names this service "Validation".
        assertEquals("Validation", completion.getServiceName());
        assertEquals(ZoneOffset.UTC, completion.getCompletedDateTime().getOffset());
        assertEquals(0, completion.getCompletedDateTime().getNano() % 1_000_000, "no finer than milliseconds");
        assertSame(reports, completion.getReports());
        assertNull(completion.getSummary());
    }

    @Test
    void send_whenTheBrokerDoesNotAcknowledge_throws() {
        when(template.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.failedFuture(new TimeoutException("delivery timed out")));

        assertThrows(IllegalStateException.class, () -> producer.send(CLEANUP_ID, List.of()));
    }

    @Test
    void sendAllFailed_listsEveryReportAsFailedWithTheSameMessage() {
        acknowledgeSends();
        Exception failure = new ReportResultsDeletionException(0,
                new CannotCreateTransactionException("Could not open JPA EntityManager for transaction"));

        producer.sendAllFailed(deadLettered(request(CLEANUP_ID, FIRST_REPORT, SECOND_REPORT)), failure);

        verify(template).send(sent.capture());
        assertEquals(CLEANUP_ID, sent.getValue().key());
        List<RetentionReportResult> reports = sent.getValue().value().getReports();
        assertEquals(List.of(FIRST_REPORT, SECOND_REPORT),
                reports.stream().map(RetentionReportResult::getReportScheduleId).toList());
        for (RetentionReportResult report : reports) {
            assertEquals(RetentionResultStatus.FAILED, report.getStatus());
            assertEquals(0, report.getRecordsAffected());
            assertEquals("Deleting the report's validation results failed: CannotCreateTransactionException",
                    report.getErrorMessage());
            assertEquals(ZoneOffset.UTC, report.getCompletedDateTime().getOffset());
        }
    }

    @Test
    void sendAllFailed_reportsWhatTheFailedAttemptDeleted() {
        acknowledgeSends();
        Exception failure = new RetentionRequestFailedException(Map.of(FIRST_REPORT, 1000L),
                new ReportResultsDeletionException(1000,
                        new CannotCreateTransactionException("Could not open JPA EntityManager for transaction")));

        producer.sendAllFailed(deadLettered(request(CLEANUP_ID, FIRST_REPORT, SECOND_REPORT)), failure);

        verify(template).send(sent.capture());
        List<RetentionReportResult> reports = sent.getValue().value().getReports();
        assertEquals(1000, reports.get(0).getRecordsAffected(), "rows that attempt deleted stay deleted");
        assertEquals(0, reports.get(1).getRecordsAffected(), "a report that attempt deleted nothing for");
        for (RetentionReportResult report : reports) {
            assertEquals(RetentionResultStatus.FAILED, report.getStatus());
            // The wrapper only carries the counts; the message still names what went wrong.
            assertEquals("Deleting the report's validation results failed: CannotCreateTransactionException",
                    report.getErrorMessage());
        }
    }

    @Test
    void sendAllFailed_withNoUsableCleanupId_sendsNothing() {
        // Report rejects a completion whose cleanup id is not a UUID, and cannot match one that has none.
        producer.sendAllFailed(deadLettered(request("not-a-uuid", FIRST_REPORT)), new RuntimeException());
        producer.sendAllFailed(deadLettered(request(null, FIRST_REPORT)), new RuntimeException());
        producer.sendAllFailed(deadLettered(null), new RuntimeException());
        producer.sendAllFailed(
                new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED, 0, 0L, CLEANUP_ID, new byte[] {1}),
                new RuntimeException());

        verifyNoInteractions(template);
    }

    @Test
    void errorMessage_namesTheFailureType_andNeverQuotesTheException() {
        String fromDelete = RetentionCompletionProducer.errorMessage(new ReportResultsDeletionException(5,
                new IllegalStateException("could not delete finding for patient 12345")));
        String fromAnythingElse = RetentionCompletionProducer.errorMessage(
                new IllegalStateException("patient 12345"));

        assertEquals("Deleting the report's validation results failed: IllegalStateException", fromDelete);
        assertEquals("Processing the retention request failed: IllegalStateException", fromAnythingElse);
        assertEquals(fromDelete, RetentionCompletionProducer.errorMessage(new RetentionRequestFailedException(
                Map.of(), new ReportResultsDeletionException(5,
                        new IllegalStateException("could not delete finding for patient 12345")))));
        assertEquals(fromAnythingElse, RetentionCompletionProducer.errorMessage(new RetentionRequestFailedException(
                Map.of(), new IllegalStateException("patient 12345"))));
        assertFalse(fromDelete.contains("12345"));
        assertFalse(fromAnythingElse.contains("12345"));
    }

    private void acknowledgeSends() {
        when(template.send(any(ProducerRecord.class))).thenReturn(CompletableFuture.completedFuture(null));
    }

    private static RetentionCheckRequested request(String cleanupId, String... reportIds) {
        return RetentionCheckRequested.builder()
                .retentionCleanupId(cleanupId)
                .mode(RetentionMode.SCRUB)
                .reports(List.of(reportIds).stream()
                        .map(id -> RetentionReport.builder().facilityId("Hospital1").reportScheduleId(id).build())
                        .toList())
                .build();
    }

    private static ConsumerRecord<String, RetentionCheckRequested> deadLettered(RetentionCheckRequested request) {
        return new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED_RETRY, 0, 0L, CLEANUP_ID, request);
    }
}
