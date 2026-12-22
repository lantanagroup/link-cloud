package com.lantanagroup.link.validation.exceptions;

/**
 * A $test-checks request could not be served now: as many tests as the service runs at once are already running,
 * or this one did not finish in the time allowed. Answered 503; the caller may try again.
 */
public class RubricCheckTestBusyException extends RuntimeException {

    public RubricCheckTestBusyException(String message) {
        super(message);
    }
}
