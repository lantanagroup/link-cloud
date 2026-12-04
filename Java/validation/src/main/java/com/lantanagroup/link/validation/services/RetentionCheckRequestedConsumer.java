package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.exceptions.ReportResultsDeletionException;
import com.lantanagroup.link.validation.exceptions.RetentionRequestFailedException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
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
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CancellationException;

/**
 * Validation's part in a retention cleanup (LEGLINK-1215): for each report in a {@code RetentionCheckRequested}, it
 * deletes what validation stores for that report, then replies with one {@code RetentionCheckComplete}.
 *
 * <p>The rules it follows are the contract's (dev-docs/retention-events.md links it):
 * <ul>
 *   <li>A request whose {@code Participants} list names other services is ignored, with no reply.</li>
 *   <li>A request is never skipped because its cleanup id was seen before. Re-sends and retries reuse the id, and a
 *       report already finished deletes nothing and is reported Completed with 0.</li>
 *   <li>One report failing does not stop the others. It is reported Failed with the count deleted before the
 *       failure, and the request is not retried.</li>
 *   <li>The database being unreachable fails the whole request. It is thrown, so the request goes through
 *       {@code -Retry}, and nothing is sent while retries remain. When retries run out, the recoverer replies with
 *       every report Failed and then routes the request to {@code -Error}. Each report carries the rows that
 *       last attempt deleted for it, which is why a request that fails as a whole is thrown as a
 *       {@link RetentionRequestFailedException}. If that reply cannot be sent the request stays unacknowledged
 *       and is redelivered.</li>
 *   <li>The offset is acknowledged only after the reply is sent: the base class acknowledges when
 *       {@link #process} returns, and the reply is sent, and waited for, inside it. A service killed part way
 *       through gets the request again. One stopped gracefully can get it twice, from the request topic and from
 *       {@code -Retry}, and replies twice; both replies are correct.</li>
 * </ul>
 */
@Service
public class RetentionCheckRequestedConsumer extends AbstractAsyncConsumer<String, RetentionCheckRequested> {
    private static final Logger logger = LoggerFactory.getLogger(RetentionCheckRequestedConsumer.class);

    /**
     * Failures that mean the database could not be reached at all, found anywhere in the cause chain. Every report
     * in the request would fail the same way, so the request is retried as a whole.
     */
    private static final Set<Class<? extends Throwable>> DATABASE_UNREACHABLE = Set.of(
            CannotCreateTransactionException.class,
            DataAccessResourceFailureException.class,
            RecoverableDataAccessException.class,
            SQLTransientConnectionException.class,
            SQLNonTransientConnectionException.class);

    private final ReportResultsDeletionService deletionService;
    private final RetentionCompletionProducer completionProducer;

    public RetentionCheckRequestedConsumer(
            ReportResultsDeletionService deletionService,
            RetentionCompletionProducer completionProducer,
            @Qualifier("retentionCheckRequestedRecoverer") ConsumerRecordRecoverer recoverer) {
        super(recoverer);
        this.deletionService = deletionService;
        this.completionProducer = completionProducer;
    }

    // A @KafkaListener, not a hand-built container: Spring only attaches the -Retry listener to topics consumed
    // this way (see validationRetryTopics in KafkaConfig).
    @KafkaListener(topics = Topics.RETENTION_CHECK_REQUESTED, containerFactory = "manualAckListenerContainerFactory")
    public void consume(ConsumerRecord<String, RetentionCheckRequested> record, Acknowledgment acknowledgment) {
        doConsume(record, acknowledgment);
    }

    @Override
    protected void process(ConsumerRecord<String, RetentionCheckRequested> record) {
        RetentionCheckRequested request = record.value();
        if (request == null) {
            throw new ValidationException("The retention request has no value");
        }
        if (!isAddressedToValidation(request)) {
            logger.info("Ignoring retention cleanup {}: its participants do not include {}",
                    LogUtils.sanitize(request.getRetentionCleanupId()), RetentionCompletionProducer.SERVICE_NAME);
            return;
        }
        // None of these can succeed on a retry, so they go straight to -Error.
        if (!RetentionCompletionProducer.isUuid(request.getRetentionCleanupId())) {
            throw new ValidationException("The retention request's cleanup id is not a UUID");
        }
        if (request.getMode() == null) {
            throw new ValidationException("The retention request has no mode");
        }
        if (request.getReports() == null || request.getReports().isEmpty()) {
            throw new ValidationException("The retention request lists no reports");
        }

        String cleanupId = request.getRetentionCleanupId();
        logger.info("Retention cleanup {} started: {} reports mode={}",
                LogUtils.sanitize(cleanupId), request.getReports().size(), request.getMode());

        List<RetentionReportResult> results = new ArrayList<>();
        RetentionReport inProgress = null;
        try {
            for (RetentionReport report : request.getReports()) {
                if (!RetentionCompletionProducer.isIdentified(report)) {
                    // Report matches a result by its report id, so there is nothing to reply about.
                    logger.warn("Retention cleanup {} lists a report with no report schedule id; skipping it",
                            LogUtils.sanitize(cleanupId));
                    continue;
                }
                inProgress = report;
                results.add(deleteReport(cleanupId, report, request.getMode()));
                inProgress = null;
            }

            // The last thing that can fail. A failure here retries the whole request, and the reports already
            // deleted come back Completed with 0.
            completionProducer.send(cleanupId, results);
        } catch (RuntimeException e) {
            // The request failed as a whole. Rows this attempt deleted stay deleted, so they travel with the
            // failure: if this was the last attempt, the reply for the dead-lettered request reports them.
            throw new RetentionRequestFailedException(deletedInThisAttempt(results, inProgress, e), e);
        }
        logger.info("Retention cleanup {} finished: {} of {} reports failed",
                LogUtils.sanitize(cleanupId),
                results.stream().filter(result -> result.getErrorMessage() != null).count(),
                results.size());
    }

    private RetentionReportResult deleteReport(String cleanupId, RetentionReport report, RetentionMode mode) {
        String reportId = report.getReportScheduleId();
        try {
            long deleted = deletionService.deleteReportResults(report.getFacilityId(), reportId, mode);
            return RetentionCompletionProducer.completed(reportId, deleted);
        } catch (CancellationException e) {
            // Shutdown: not this report's failure, so no reply now. The base class moves the request to -Retry
            // like any other failure, and it is processed again after the restart.
            throw e;
        } catch (RuntimeException e) {
            if (isDatabaseUnreachable(e)) {
                logger.warn("Retention cleanup {} cannot reach the database; failing the whole request",
                        LogUtils.sanitize(cleanupId), e);
                throw e;
            }
            // The full exception stays here, tagged with the cleanup id; the reply carries only its type.
            logger.error("Retention cleanup {} failed for report {} facility {}",
                    LogUtils.sanitize(cleanupId),
                    LogUtils.sanitize(reportId),
                    LogUtils.sanitize(report.getFacilityId()),
                    e);
            long deleted = e instanceof ReportResultsDeletionException deletion ? deletion.getRecordsDeleted() : 0;
            return RetentionCompletionProducer.failed(reportId, deleted, RetentionCompletionProducer.errorMessage(e));
        }
    }

    /** The rows deleted so far in this attempt, by report: the reports finished, and the one that was under way. */
    private static Map<String, Long> deletedInThisAttempt(
            List<RetentionReportResult> finished, RetentionReport inProgress, RuntimeException failure) {
        Map<String, Long> deleted = new LinkedHashMap<>();
        for (RetentionReportResult result : finished) {
            deleted.merge(result.getReportScheduleId(), result.getRecordsAffected(), Long::sum);
        }
        if (inProgress != null && failure instanceof ReportResultsDeletionException deletion) {
            deleted.merge(inProgress.getReportScheduleId(), deletion.getRecordsDeleted(), Long::sum);
        }
        return deleted;
    }

    /** An empty or absent participants list means every participant; otherwise only those it names. */
    private static boolean isAddressedToValidation(RetentionCheckRequested request) {
        List<String> participants = request.getParticipants();
        return participants == null
                || participants.isEmpty()
                || participants.stream().anyMatch(RetentionCompletionProducer.SERVICE_NAME::equalsIgnoreCase);
    }

    private static boolean isDatabaseUnreachable(Throwable failure) {
        for (Throwable cause = failure; cause != null; cause = cause.getCause()) {
            for (Class<? extends Throwable> type : DATABASE_UNREACHABLE) {
                if (type.isInstance(cause)) {
                    return true;
                }
            }
            if (cause.getCause() == cause) {
                break;
            }
        }
        return false;
    }
}
