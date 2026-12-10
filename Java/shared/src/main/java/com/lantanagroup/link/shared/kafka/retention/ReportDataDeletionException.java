package com.lantanagroup.link.shared.kafka.retention;

import lombok.Getter;

/**
 * Deleting what a service stores for a report stopped part way. The records counted by
 * {@link #getRecordsDeleted()} were deleted before the failure and stay deleted; running the delete again removes
 * the rest.
 */
@Getter
public class ReportDataDeletionException extends RuntimeException {
    private final long recordsDeleted;

    public ReportDataDeletionException(long recordsDeleted, Throwable cause) {
        super("Deleting the report's data failed after " + recordsDeleted + " records", cause);
        this.recordsDeleted = recordsDeleted;
    }
}
