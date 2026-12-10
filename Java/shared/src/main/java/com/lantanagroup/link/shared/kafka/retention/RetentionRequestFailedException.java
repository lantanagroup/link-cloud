package com.lantanagroup.link.shared.kafka.retention;

import java.util.Map;

/**
 * A retention request failed as a whole, so it is retried or dead-lettered and not answered report by report.
 * It carries the records this attempt deleted for each report before it failed. They were committed and stay
 * deleted, so the reply for a dead-lettered request can still report them. The cause is what went wrong.
 */
public class RetentionRequestFailedException extends RuntimeException {
    private final Map<String, Long> recordsDeletedByReport;

    /**
     * @param recordsDeletedByReport records deleted in this attempt, by report schedule id; a report the attempt
     *                               did not reach is simply absent
     */
    public RetentionRequestFailedException(Map<String, Long> recordsDeletedByReport, Throwable cause) {
        super("The retention request failed after deleting "
                + recordsDeletedByReport.values().stream().mapToLong(Long::longValue).sum()
                + " records in this attempt", cause);
        this.recordsDeletedByReport = Map.copyOf(recordsDeletedByReport);
    }

    /** The records this attempt deleted for the report, or 0 when it deleted none or did not reach it. */
    public long getRecordsDeleted(String reportScheduleId) {
        return reportScheduleId == null ? 0 : recordsDeletedByReport.getOrDefault(reportScheduleId, 0L);
    }
}
