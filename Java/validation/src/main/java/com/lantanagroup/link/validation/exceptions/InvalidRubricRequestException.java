package com.lantanagroup.link.validation.exceptions;

import com.lantanagroup.link.validation.utils.BoundedErrors;

import java.util.List;

/**
 * A request to the rubric registry asked for something it does not offer, such as sorting the list by a
 * property that cannot be sorted on. Distinct from {@link InvalidRubricDefinitionException}: nothing is
 * wrong with any rubric.
 */
public class InvalidRubricRequestException extends RuntimeException {

    // each rule the request broke, when there is more to say than the message; null otherwise
    private final List<String> errors;

    public InvalidRubricRequestException(String message) {
        this(message, null);
    }

    public InvalidRubricRequestException(String message, List<String> errors) {
        super(BoundedErrors.shorten(message));
        this.errors = errors == null ? null : List.copyOf(BoundedErrors.of(errors));
    }

    public List<String> getErrors() {
        return errors;
    }
}
