package com.lantanagroup.link.validation.exceptions;

/**
 * The sample input is not there to serve: no file could be read, or what was read is not a FHIR Bundle in JSON.
 * The reason is logged when the service loads the sample; the client is only told it is unavailable.
 */
public class RubricSampleUnavailableException extends RuntimeException {

    public RubricSampleUnavailableException() {
        this("Sample is unavailable");
    }

    protected RubricSampleUnavailableException(String message) {
        super(message);
    }
}
