package com.lantanagroup.link.measureeval.exceptions;

/** The database kept rejecting a call for using too much throughput until the tries ran out. */
public class DatabaseThrottledException extends RuntimeException {
    public DatabaseThrottledException(int attempts, Throwable cause) {
        super("The database throttled the same call " + attempts + " times", cause);
    }
}
