package com.lantanagroup.link.validation.exceptions;

import com.lantanagroup.link.validation.utils.BoundedErrors;

public class PayloadParseException extends RuntimeException {
    public PayloadParseException(String message, Throwable cause) {
        super(BoundedErrors.shorten(message), cause);
    }
}
