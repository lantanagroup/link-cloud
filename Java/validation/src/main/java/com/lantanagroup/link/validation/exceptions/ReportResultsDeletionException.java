package com.lantanagroup.link.validation.exceptions;

import lombok.Getter;

/**
 * Deleting a report's validation results stopped part way. The rows counted by {@link #getRecordsDeleted()} were
 * committed before the failure and stay deleted; running the delete again removes the rest.
 */
@Getter
public class ReportResultsDeletionException extends RuntimeException {
    private final long recordsDeleted;

    public ReportResultsDeletionException(long recordsDeleted, Throwable cause) {
        super("Deleting the report's validation results failed after " + recordsDeleted + " rows", cause);
        this.recordsDeleted = recordsDeleted;
    }
}
