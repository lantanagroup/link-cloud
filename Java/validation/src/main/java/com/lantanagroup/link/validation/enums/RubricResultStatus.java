package com.lantanagroup.link.validation.enums;

public enum RubricResultStatus {
    ACCEPTABLE,
    /** Passes like ACCEPTABLE and costs no score; it only says there are INFORMATION findings to read. */
    ACCEPTABLE_WITH_INFORMATION,
    ACCEPTABLE_WITH_WARNINGS,
    UNACCEPTABLE,
    INCONCLUSIVE
}
