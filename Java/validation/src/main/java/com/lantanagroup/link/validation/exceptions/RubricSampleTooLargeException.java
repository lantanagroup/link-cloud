package com.lantanagroup.link.validation.exceptions;

/**
 * The sample input is larger than {@code link.rubric.sample-max-bytes} allows, so it is not sent. Unlike a sample that
 * could not be loaded, the client is told why, with the size and the limit, since neither is secret and both say what
 * to fix. It is a kind of {@link RubricSampleUnavailableException}, so it is answered the same way, with a 503.
 */
public class RubricSampleTooLargeException extends RubricSampleUnavailableException {

    private final long sizeBytes;
    private final long maxBytes;

    public RubricSampleTooLargeException(long sizeBytes, long maxBytes) {
        super("Sample is too large to send: it is " + sizeBytes + " bytes and the limit is " + maxBytes + " bytes");
        this.sizeBytes = sizeBytes;
        this.maxBytes = maxBytes;
    }

    public long getSizeBytes() {
        return sizeBytes;
    }

    public long getMaxBytes() {
        return maxBytes;
    }
}
