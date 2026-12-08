package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckComplete;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionCheckRequested;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReport;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionReportResult;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionResultStatus;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.exceptions.ReportResultsDeletionException;
import com.lantanagroup.link.validation.exceptions.RetentionRequestFailedException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.stereotype.Service;
import org.springframework.util.StringUtils;

import java.time.OffsetDateTime;
import java.time.ZoneOffset;
import java.time.temporal.ChronoUnit;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.ExecutionException;

/**
 * Sends validation's reply to a retention cleanup request: one {@code RetentionCheckComplete} per request, listing
 * every report in it. See dev-docs/retention-events.md and the contract it links.
 */
@Service
public class RetentionCompletionProducer {
    private static final Logger logger = LoggerFactory.getLogger(RetentionCompletionProducer.class);

    /** The name Report's {@code Retention:Participants} configuration knows this service by. */
    public static final String SERVICE_NAME = "Validation";

    private final KafkaTemplate<String, RetentionCheckComplete> template;

    public RetentionCompletionProducer(
            @Qualifier("defaultKafkaTemplate") KafkaTemplate<String, RetentionCheckComplete> template) {
        this.template = template;
    }

    /**
     * Sends the completion and waits for the broker to acknowledge it, so the caller can commit the request's
     * offset knowing the reply exists. The producer gives up after its delivery timeout, which bounds the wait.
     *
     * @throws IllegalStateException when the completion could not be sent
     */
    public void send(String retentionCleanupId, List<RetentionReportResult> reports) {
        RetentionCheckComplete completion = RetentionCheckComplete.builder()
                .retentionCleanupId(retentionCleanupId)
                .serviceName(SERVICE_NAME)
                .completedDateTime(now())
                .reports(reports)
                .build();
        try {
            // Keyed by the cleanup id, as the request is, so Report reads one cleanup's replies in order.
            template.send(new ProducerRecord<>(Topics.RETENTION_CHECK_COMPLETE, retentionCleanupId, completion))
                    .get();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw new IllegalStateException("Interrupted while sending the retention completion", e);
        } catch (ExecutionException e) {
            throw new IllegalStateException("Sending the retention completion failed", e.getCause());
        }
    }

    /**
     * Replies to a request that is about to be routed to its {@code -Error} topic, listing every report in it as
     * failed with the same message: being dead-lettered never replaces the completion. A report's count is what
     * the failed attempt deleted for it, when the failure says so, because those rows are gone even though the
     * request failed; otherwise 0. Rows deleted by earlier attempts are not counted. Runs as the recoverer's
     * hook before the request is published to {@code -Error}. If the reply cannot be sent this throws, and the
     * request is then redelivered and not dead-lettered, so this can run more than once for one request.
     */
    public void sendAllFailed(ConsumerRecord<?, ?> record, Exception failure) {
        if (!(record.value() instanceof RetentionCheckRequested request)
                || !isUuid(request.getRetentionCleanupId())
                || request.getReports() == null) {
            // Report cannot match a reply that has no cleanup id, so there is nothing useful to send.
            logger.error("A retention request on {} is being dead-lettered and cannot be answered: it has no readable"
                    + " cleanup id or reports", LogUtils.sanitize(record.topic()));
            return;
        }
        String errorMessage = errorMessage(failure);
        RetentionRequestFailedException attempt =
                failure instanceof RetentionRequestFailedException carrier ? carrier : null;
        List<RetentionReportResult> reports = request.getReports().stream()
                .filter(RetentionCompletionProducer::isIdentified)
                .map(report -> failed(
                        report.getReportScheduleId(),
                        attempt == null ? 0 : attempt.getRecordsDeleted(report.getReportScheduleId()),
                        errorMessage))
                .toList();
        send(request.getRetentionCleanupId(), reports);
        logger.error("Retention cleanup {} is being dead-lettered; reported its {} reports as Failed: {}",
                LogUtils.sanitize(request.getRetentionCleanupId()), reports.size(), errorMessage);
    }

    public static RetentionReportResult completed(String reportScheduleId, long recordsAffected) {
        return RetentionReportResult.builder()
                .reportScheduleId(reportScheduleId)
                .status(RetentionResultStatus.COMPLETED)
                .recordsAffected(recordsAffected)
                .completedDateTime(now())
                .build();
    }

    public static RetentionReportResult failed(String reportScheduleId, long recordsAffected, String errorMessage) {
        return RetentionReportResult.builder()
                .reportScheduleId(reportScheduleId)
                .status(RetentionResultStatus.FAILED)
                .recordsAffected(recordsAffected)
                .errorMessage(errorMessage)
                .completedDateTime(now())
                .build();
    }

    /**
     * What a failed result says went wrong: a description written here and the exception's type. Never the
     * exception's own message, which can quote data; the full exception goes to the log.
     */
    public static String errorMessage(Throwable failure) {
        if (failure instanceof RetentionRequestFailedException && failure.getCause() != null) {
            // Only the carrier for the attempt's counts; what went wrong is its cause.
            failure = failure.getCause();
        }
        if (failure instanceof ReportResultsDeletionException && failure.getCause() != null) {
            return "Deleting the report's validation results failed: "
                    + failure.getCause().getClass().getSimpleName();
        }
        return "Processing the retention request failed: " + failure.getClass().getSimpleName();
    }

    /** Whether a report in a request can be replied about: Report matches a result by its report schedule id. */
    public static boolean isIdentified(RetentionReport report) {
        return report != null && StringUtils.hasText(report.getReportScheduleId());
    }

    /** Report rejects a completion whose cleanup id is not a UUID. */
    public static boolean isUuid(String value) {
        if (!StringUtils.hasText(value)) {
            return false;
        }
        try {
            UUID.fromString(value);
            return true;
        } catch (IllegalArgumentException e) {
            return false;
        }
    }

    /** To the millisecond: the clock gives nanoseconds, more digits than a .NET reader keeps. */
    private static OffsetDateTime now() {
        return OffsetDateTime.now(ZoneOffset.UTC).truncatedTo(ChronoUnit.MILLIS);
    }
}
