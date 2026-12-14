package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.KafkaConfig;
import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import com.lantanagroup.link.shared.kafka.retention.RetentionRequestFailedException;
import com.mongodb.MongoNotPrimaryException;
import com.mongodb.MongoSecurityException;
import com.mongodb.MongoSocketReadException;
import com.mongodb.MongoTimeoutException;
import com.mongodb.MongoWriteException;
import com.mongodb.ServerAddress;
import com.mongodb.WriteError;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.bson.BsonDocument;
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
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;

import java.util.List;
import java.util.Set;
import java.util.concurrent.CompletableFuture;
import java.util.stream.Stream;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.lenient;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

/**
 * What MeasureEval adds to the shared participant: its name, its delete, its failure text, and which failures mean
 * its database is unavailable. How requests are handled is tested in shared, by AbstractRetentionParticipantTest.
 */
@ExtendWith(MockitoExtension.class)
class RetentionCheckRequestedConsumerTest {
    private static final String CLEANUP_ID = "6f1c2a9e-4b7d-4c1e-9a53-2d8e7f0b1c34";
    private static final String FACILITY_ID = "Hospital1";
    private static final String REPORT_ID = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";
    private static final ServerAddress SERVER = new ServerAddress();

    @Mock private ReportClinicalDataDeletionService deletionService;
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
    void report_isDeletedByTheDeletionService_andAnsweredAsMeasureEval() {
        when(deletionService.deleteReportData(FACILITY_ID, REPORT_ID, RetentionMode.PURGE)).thenReturn(12L);

        consume(Topics.RETENTION_CHECK_REQUESTED, request(RetentionMode.PURGE), null);

        RetentionCheckComplete reply = onlyReply();
        // Report's default Retention:Participants names this service "MeasureEval".
        assertEquals("MeasureEval", reply.getServiceName());
        assertEquals(RetentionResultStatus.COMPLETED, reply.getReports().get(0).getStatus());
        assertEquals(12, reply.getReports().get(0).getRecordsAffected());
        verify(acknowledgment).acknowledge();
    }

    @Test
    void failedDelete_isDescribedWithoutQuotingTheDatabase() {
        MongoWriteException quotesData = new MongoWriteException(
                new WriteError(121, "validation failed for patient 12345", new BsonDocument()), SERVER, Set.of());
        when(deletionService.deleteReportData(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(7,
                        new DataIntegrityViolationException(quotesData.getMessage(), quotesData)));

        consume(Topics.RETENTION_CHECK_REQUESTED, request(RetentionMode.SCRUB), null);

        RetentionReportResult result = onlyReply().getReports().get(0);
        assertEquals(RetentionResultStatus.FAILED, result.getStatus());
        assertEquals(7, result.getRecordsAffected());
        assertEquals("Deleting the report's stored resources failed: DataIntegrityViolationException",
                result.getErrorMessage());
    }

    private static Stream<Exception> databaseUnavailable() {
        return Stream.of(
                new DatabaseThrottledException(10, null),
                new MongoTimeoutException("no server available"),
                new MongoSocketReadException("connection dropped", SERVER),
                new MongoSecurityException(null, "authentication failed"),
                new MongoNotPrimaryException(new BsonDocument(), SERVER),
                new DataAccessResourceFailureException("connection dropped"),
                new RuntimeException("wrapped", new MongoTimeoutException("no server available")));
    }

    @ParameterizedTest
    @MethodSource("databaseUnavailable")
    void databaseUnavailable_failsTheWholeRequest_withNoReply(Exception unavailable) {
        when(deletionService.deleteReportData(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB))
                .thenThrow(new ReportDataDeletionException(0, unavailable));

        consume(Topics.RETENTION_CHECK_REQUESTED, request(RetentionMode.SCRUB), null);

        verify(recoverer).accept(any(), any(RetentionRequestFailedException.class));
        verifyNoInteractions(replies);
    }

    @Test
    void retryThatValidationAskedFor_isIgnored() {
        consume(Topics.RETENTION_CHECK_REQUESTED_RETRY, request(RetentionMode.SCRUB), "Validation");

        verifyNoInteractions(deletionService, replies, recoverer);
        verify(acknowledgment).acknowledge();
    }

    private void consume(String topic, RetentionCheckRequested request, String exceptionService) {
        ConsumerRecord<String, RetentionCheckRequested> record =
                new ConsumerRecord<>(topic, 0, 0L, CLEANUP_ID, request);
        if (exceptionService != null) {
            record.headers().add(Headers.EXCEPTION_SERVICE, Headers.getBytes(exceptionService));
        }
        consumer.consume(record, acknowledgment);
        consumer.close(); // waits for the request to finish
    }

    @SuppressWarnings("unchecked")
    private RetentionCheckComplete onlyReply() {
        ArgumentCaptor<ProducerRecord<String, RetentionCheckComplete>> sent =
                ArgumentCaptor.forClass(ProducerRecord.class);
        verify(replies).send(sent.capture());
        return sent.getValue().value();
    }

    private static RetentionCheckRequested request(RetentionMode mode) {
        return RetentionCheckRequested.builder()
                .retentionCleanupId(CLEANUP_ID)
                .mode(mode)
                .reports(List.of(
                        RetentionReport.builder().facilityId(FACILITY_ID).reportScheduleId(REPORT_ID).build()))
                .build();
    }
}
