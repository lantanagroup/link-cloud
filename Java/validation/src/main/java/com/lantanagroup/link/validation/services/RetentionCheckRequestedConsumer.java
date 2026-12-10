package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.retention.AbstractRetentionParticipant;
import com.lantanagroup.link.shared.kafka.retention.RetentionCompletionProducer;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.dao.DataAccessResourceFailureException;
import org.springframework.dao.RecoverableDataAccessException;
import org.springframework.kafka.annotation.KafkaListener;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.stereotype.Service;
import org.springframework.transaction.CannotCreateTransactionException;

import java.sql.SQLNonTransientConnectionException;
import java.sql.SQLTransientConnectionException;
import java.util.Set;

/**
 * Validation's part in a retention cleanup (LEGLINK-1215): {@link ReportResultsDeletionService} deletes what
 * validation stores for each report. How a request is handled, retried and answered is
 * {@link AbstractRetentionParticipant}'s.
 */
@Service
public class RetentionCheckRequestedConsumer extends AbstractRetentionParticipant {
    /** The name Report's {@code Retention:Participants} configuration knows this service by. */
    public static final String SERVICE_NAME = "Validation";

    public static final String FAILURE_DESCRIPTION = "Deleting the report's validation results failed";

    /**
     * Failures that mean the database could not be reached at all. Every report in the request would fail the same
     * way, so the request is retried as a whole.
     */
    private static final Set<Class<? extends Throwable>> DATABASE_UNREACHABLE = Set.of(
            CannotCreateTransactionException.class,
            DataAccessResourceFailureException.class,
            RecoverableDataAccessException.class,
            SQLTransientConnectionException.class,
            SQLNonTransientConnectionException.class);

    private final ReportResultsDeletionService deletionService;

    public RetentionCheckRequestedConsumer(
            ReportResultsDeletionService deletionService,
            RetentionCompletionProducer completionProducer,
            @Qualifier("retentionCheckRequestedRecoverer") ConsumerRecordRecoverer recoverer) {
        super(completionProducer, recoverer);
        this.deletionService = deletionService;
    }

    // A @KafkaListener, not a hand-built container: Spring only attaches the -Retry listener to topics consumed
    // this way (see validationRetryTopics in KafkaConfig).
    @KafkaListener(topics = Topics.RETENTION_CHECK_REQUESTED, containerFactory = "manualAckListenerContainerFactory")
    public void consume(ConsumerRecord<String, RetentionCheckRequested> record, Acknowledgment acknowledgment) {
        doConsume(record, acknowledgment);
    }

    @Override
    protected long deleteReport(String facilityId, String reportScheduleId, RetentionMode mode) {
        return deletionService.deleteReportResults(facilityId, reportScheduleId, mode);
    }

    @Override
    protected boolean isRequestWideFailure(Throwable failure) {
        return causeChainContains(failure, DATABASE_UNREACHABLE);
    }
}
