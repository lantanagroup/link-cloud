package com.lantanagroup.link.validation.exceptions;

import com.lantanagroup.link.validation.utils.BoundedErrors;

import java.util.List;

public class InvalidRubricDefinitionException extends RuntimeException {

    private final List<String> errors;

    public InvalidRubricDefinitionException(String message, List<String> errors) {
        super(BoundedErrors.shorten(message));
        this.errors = BoundedErrors.of(errors);
    }

    public List<String> getErrors() {
        return errors;
    }
}
