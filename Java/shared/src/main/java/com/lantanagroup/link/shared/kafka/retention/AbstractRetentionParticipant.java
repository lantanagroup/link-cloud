package com.lantanagroup.link.shared.kafka.retention;

import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.kafka.RetryTopicRecovererFactory;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.utils.LogUtils;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;

import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.CancellationException;

/**
 * A service's part in a retention cleanup: for each report in a {@code RetentionCheckRequested}, it deletes what
 * the service stores for that report, then replies with one {@code RetentionCheckComplete}. A service supplies what
 * to delete and which failures would hit every report; everything else is the same for all of them and lives here.
 *
 * <p>The rules it follows are the contract's (dev-docs/retention-events.md links it):
 * <ul>
 *   <li>A request whose {@code Participants} list names other services is ignored, with no reply.</li>
 *   <li>A retry that another service asked for is ignored too. All participants read the same {@code -Retry} topic;
 *       see {@link RetentionRetryRouting}.</li>
 *   <li>A request is never skipped because its cleanup id was seen before. Re-sends and retries reuse the id, and a
 *       report already finished deletes nothing and is reported Completed with 0.</li>
 *   <li>One report failing does not stop the others. It is reported Failed with the count deleted before the
 *       failure, and the request is not retried.</li>
 *   <li>A failure every report would hit, such as the database being unreachable, fails the whole request. It is
 *       thrown, so the request goes through {@code -Retry}, and nothing is sent while retries remain. When retries
 *       run out, the recoverer replies with every report Failed and then routes the request to {@code -Error}. Each
 *       report carries the records that last attempt deleted for it, which is why a request that fails as a whole is
 *       thrown as a {@link RetentionRequestFailedException}. If that reply cannot be sent the request stays
 *       unacknowledged and is redelivered.</li>
 *   <li>The offset is acknowledged only after the reply is sent: the base class acknowledges when
 *       {@link #process} returns, and the reply is sent, and waited for, inside it. A service killed part way
 *       through gets the request again. One stopped gracefully can get it twice, from the request topic and from
 *       {@code -Retry}, and replies twice; both replies are correct.</li>
 * </ul>
 *
 * <p>The subclass holds the {@code @KafkaListener} method, which only calls {@link #doConsume}. Spring attaches the
 * {@code -Retry} listener only to topics consumed that way, so a hand-built container would never see a retry.
 */
public abstract class AbstractRetentionParticipant extends AbstractAsyncConsumer<String, RetentionCheckRequested> {
    // Named after the subclass, so each service's log lines keep their own logger.
    private final Logger logger = LoggerFactory.getLogger(getClass());

    private final RetentionCompletionProducer completionProducer;

    protected AbstractRetentionParticipant(
            RetentionCompletionProducer completionProducer, ConsumerRecordRecoverer recoverer) {
        super(recoverer);
        this.completionProducer = completionProducer;
    }

    /**
     * Deletes what the service stores for one report. Must be safe to repeat: a report with nothing left deletes 0.
     *
     * @return the number of records deleted
     * @throws ReportDataDeletionException when it fails part way; it carries the number deleted before that
     * @throws CancellationException       when the thread is interrupted, as on shutdown
     */
    protected abstract long deleteReport(String facilityId, String reportScheduleId, RetentionMode mode);

    /**
     * Whether every report in the request would fail the same way, so that the request is retried as a whole. The
     * failure can be anywhere in the cause chain; see {@link #causeChainContains}.
     */
    protected abstract boolean isRequestWideFailure(Throwable failure);

    protected static boolean causeChainContains(Throwable failure, Set<Class<? extends Throwable>> types) {
        // The recoverer classifies poison with the same walk.
        return RetryTopicRecovererFactory.isNonRetryable(failure, types);
    }

    @Override
    protected final void process(ConsumerRecord<String, RetentionCheckRequested> record) {
        if (RetentionRetryRouting.isForeignRetry(record, completionProducer.getServiceName())) {
            logger.debug("Ignoring a retention retry that another service asked for");
            return;
        }
        RetentionCheckRequested request = record.value();
        if (request == null) {
            throw new ValidationException("The retention request has no value");
        }
        if (!isAddressedToThisService(request)) {
            logger.info("Ignoring retention cleanup {}: its participants do not include {}",
                    LogUtils.sanitize(request.getRetentionCleanupId()), completionProducer.getServiceName());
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
                results.add(processReport(cleanupId, report, request.getMode()));
                inProgress = null;
            }

            // The last thing that can fail. A failure here retries the whole request, and the reports already
            // deleted come back Completed with 0.
            completionProducer.send(cleanupId, results);
        } catch (RuntimeException e) {
            // The request failed as a whole. Records this attempt deleted stay deleted, so they travel with the
            // failure: if this was the last attempt, the reply for the dead-lettered request reports them.
            throw new RetentionRequestFailedException(deletedInThisAttempt(results, inProgress, e), e);
        }
        logger.info("Retention cleanup {} finished: {} of {} reports failed",
                LogUtils.sanitize(cleanupId),
                results.stream().filter(result -> result.getErrorMessage() != null).count(),
                results.size());
    }

    private RetentionReportResult processReport(String cleanupId, RetentionReport report, RetentionMode mode) {
        String reportId = report.getReportScheduleId();
        try {
            long deleted = deleteReport(report.getFacilityId(), reportId, mode);
            return RetentionCompletionProducer.completed(reportId, deleted);
        } catch (CancellationException e) {
            // Shutdown: not this report's failure, so no reply now. The base class moves the request to -Retry
            // like any other failure, and it is processed again after the restart.
            throw e;
        } catch (RuntimeException e) {
            if (isRequestWideFailure(e)) {
                logger.warn("Retention cleanup {} hit a failure that would stop every report; failing the whole request",
                        LogUtils.sanitize(cleanupId), e);
                throw e;
            }
            // The full exception stays here, tagged with the cleanup id; the reply carries only its type.
            logger.error("Retention cleanup {} failed for report {} facility {}",
                    LogUtils.sanitize(cleanupId),
                    LogUtils.sanitize(reportId),
                    LogUtils.sanitize(report.getFacilityId()),
                    e);
            long deleted = e instanceof ReportDataDeletionException deletion ? deletion.getRecordsDeleted() : 0;
            return RetentionCompletionProducer.failed(reportId, deleted, completionProducer.errorMessage(e));
        }
    }

    /** The records deleted so far in this attempt, by report: the reports finished, and the one under way. */
    private static Map<String, Long> deletedInThisAttempt(
            List<RetentionReportResult> finished, RetentionReport inProgress, RuntimeException failure) {
        Map<String, Long> deleted = new LinkedHashMap<>();
        for (RetentionReportResult result : finished) {
            deleted.merge(result.getReportScheduleId(), result.getRecordsAffected(), Long::sum);
        }
        if (inProgress != null && failure instanceof ReportDataDeletionException deletion) {
            deleted.merge(inProgress.getReportScheduleId(), deletion.getRecordsDeleted(), Long::sum);
        }
        return deleted;
    }

    /** An empty or absent participants list means every participant; otherwise only those it names. */
    private boolean isAddressedToThisService(RetentionCheckRequested request) {
        List<String> participants = request.getParticipants();
        return participants == null
                || participants.isEmpty()
                || participants.stream().anyMatch(completionProducer.getServiceName()::equalsIgnoreCase);
    }
}
