package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.enums.Severity;

/**
 * What the pre-qualification outputs take from one rubric check: its declared severity and its
 * {@code failureMessage}. Either may be null.
 */
public record RubricCheckInfo(Severity severity, String failureMessage) {
}
