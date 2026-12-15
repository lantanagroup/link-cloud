package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import com.lantanagroup.link.shared.kafka.retention.RetentionRequestFailedException;
import com.lantanagroup.link.validation.configs.KafkaConfig;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.MethodSource;
import org.mockito.ArgumentCaptor;
import org.mockito.Mock;
import org.mockito.junit.jupiter.MockitoExtension;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.dao.DataIntegrityViolationException;
import org.springframework.dao.RecoverableDataAccessException;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.transaction.CannotCreateTransactionException;

import java.sql.SQLNonTransientConnectionException;
import java.sql.SQLTransientConnectionException;
import java.util.List;
import java.util.concurrent.CompletableFuture;
import java.util.stream.Stream;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.lenient;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

/**
 * What validation adds to the shared participant: its name, its delete, its failure text, and which failures mean
 * its database is unreachable. How requests are handled is tested in shared, by AbstractRetentionParticipantTest.
 */
@ExtendWith(MockitoExtension.class)
class RetentionCheckRequestedConsumerTest {
    private static final String CLEANUP_ID = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
    private static final String FACILITY_ID = "Hospital1";
    private static final String REPORT_ID = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";

    @Mock private ReportResultsDeletionService deletionService;
    @Mock private KafkaTemplate<String, RetentionCheckComplete> replies;
    @Mock private ConsumerRecordRecoverer recoverer;
    @Mock private Acknowledgment acknowledgment;

    private RetentionCheckRequestedConsumer consumer;

    @BeforeEach
    void setUp() {
        lenient().when(replies.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.completedFuture(null));
        consumer = new RetentionCheckRequestedConsumer(
                deletionService, new KafkaConfig().retentionCompletionProducer(replies), recoverer);
    }

    @Test
    void report_isDeletedByTheDeletionService_andAnsweredAsValidation() {
        when(deletionService.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.PURGE)).thenReturn(12L);

        consume(request(RetentionMode.PURGE, null));

        RetentionCheckComplete reply = onlyReply();
        // Report's default Retention:Participants names this service "Validation".
        assertEquals("Validation", reply.getServiceName());
        assertEquals(RetentionResultStatus.COMPLETED, reply.getReports().get(0).getStatus());
        assertEquals(12, reply.getReports().get(0).getRecordsAffected());
    }

    @Test
    void failedDelete_isDescribedAsValidationResults() {
        when(deletionService.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(7,
                        new DataIntegrityViolationException("row for patient 12345 is referenced")));

        consume(request(RetentionMode.SCRUB, null));

        RetentionReportResult result = onlyReply().getReports().get(0);
        assertEquals(RetentionResultStatus.FAILED, result.getStatus());
        assertEquals(7, result.getRecordsAffected());
        assertEquals("Deleting the report's validation results failed: DataIntegrityViolationException",
                result.getErrorMessage());
    }

    private static Stream<Exception> databaseUnreachable() {
        return Stream.of(
                new CannotCreateTransactionException("no connection"),
                new DataAccessResourceFailureException("no connection"),
                new RecoverableDataAccessException("connection dropped"),
                new RuntimeException(new SQLTransientConnectionException("pool timed out")),
                new RuntimeException(new SQLNonTransientConnectionException("login failed")));
    }

    @ParameterizedTest
    @MethodSource("databaseUnreachable")
    void databaseUnreachable_failsTheWholeRequest_withNoReply(Exception unreachable) {
        when(deletionService.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(0, unreachable));

        consume(request(RetentionMode.SCRUB, null));

        verify(recoverer).accept(any(), any(RetentionRequestFailedException.class));
        verifyNoInteractions(replies);
    }

    @Test
    void requestForOtherServices_isIgnored() {
        consume(request(RetentionMode.SCRUB, List.of("MeasureEval")));

        verifyNoInteractions(deletionService, replies, recoverer);
        verify(acknowledgment).acknowledge();
    }

    private void consume(RetentionCheckRequested request) {
        consumer.consume(
                new ConsumerRecord<>(Topics.RETENTION_CHECK_REQUESTED, 0, 0L, CLEANUP_ID, request), acknowledgment);
        consumer.close(); // waits for the request to finish
    }

    @SuppressWarnings("unchecked")
    private RetentionCheckComplete onlyReply() {
        ArgumentCaptor<ProducerRecord<String, RetentionCheckComplete>> sent =
                ArgumentCaptor.forClass(ProducerRecord.class);
        verify(replies).send(sent.capture());
        return sent.getValue().value();
    }

    private static RetentionCheckRequested request(RetentionMode mode, List<String> participants) {
        return RetentionCheckRequested.builder()
                .retentionCleanupId(CLEANUP_ID)
                .mode(mode)
                .reports(List.of(
                        RetentionReport.builder().facilityId(FACILITY_ID).reportScheduleId(REPORT_ID).build()))
                .participants(participants)
                .build();
    }
}
