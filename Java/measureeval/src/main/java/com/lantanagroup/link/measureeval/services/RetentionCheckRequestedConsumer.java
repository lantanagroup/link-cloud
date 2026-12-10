package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.retention.AbstractRetentionParticipant;
import com.lantanagroup.link.shared.kafka.retention.RetentionCompletionProducer;
import com.mongodb.MongoConnectionPoolClearedException;
import com.mongodb.MongoNodeIsRecoveringException;
import com.mongodb.MongoNotPrimaryException;
import com.mongodb.MongoSecurityException;
import com.mongodb.MongoSocketException;
import com.mongodb.MongoTimeoutException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.kafka.annotation.KafkaListener;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.stereotype.Service;

import java.util.Set;

/**
 * MeasureEval's part in a retention cleanup (LEGLINK-1214): {@link ReportClinicalDataDeletionService} deletes the
 * resources stored for each report. How a request is handled, retried and answered is
 * {@link AbstractRetentionParticipant}'s.
 */
@Service
public class RetentionCheckRequestedConsumer extends AbstractRetentionParticipant {
    /** The name Report's {@code Retention:Participants} configuration knows this service by. */
    public static final String SERVICE_NAME = "MeasureEval";

    public static final String FAILURE_DESCRIPTION = "Deleting the report's stored resources failed";

    /**
     * Failures that mean the database cannot be reached, will not let this service in, or has no throughput to
     * spare. Every report in the request would fail the same way, so the request is retried as a whole.
     */
    private static final Set<Class<? extends Throwable>> DATABASE_UNAVAILABLE = Set.of(
            DatabaseThrottledException.class,
            MongoTimeoutException.class,
            MongoSocketException.class,
            MongoSecurityException.class,
            MongoConnectionPoolClearedException.class,
            MongoNotPrimaryException.class,
            MongoNodeIsRecoveringException.class,
            DataAccessResourceFailureException.class);

    private final ReportClinicalDataDeletionService deletionService;

    public RetentionCheckRequestedConsumer(
            ReportClinicalDataDeletionService deletionService,
            RetentionCompletionProducer completionProducer,
            @Qualifier("retentionCheckRequestedRecoverer") ConsumerRecordRecoverer recoverer) {
        super(completionProducer, recoverer);
        this.deletionService = deletionService;
    }

    // A @KafkaListener, not a hand-built container: Spring only attaches the -Retry listener to topics consumed
    // this way (see measureEvalRetryTopics in KafkaConfig).
    @KafkaListener(topics = Topics.RETENTION_CHECK_REQUESTED, containerFactory = "manualAckListenerContainerFactory")
    public void consume(ConsumerRecord<String, RetentionCheckRequested> record, Acknowledgment acknowledgment) {
        doConsume(record, acknowledgment);
    }

    @Override
    protected long deleteReport(String facilityId, String reportScheduleId, RetentionMode mode) {
        return deletionService.deleteReportData(facilityId, reportScheduleId, mode);
    }

    @Override
    protected boolean isRequestWideFailure(Throwable failure) {
        return causeChainContains(failure, DATABASE_UNAVAILABLE);
    }
}
