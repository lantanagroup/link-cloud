package com.lantanagroup.link.validation.enums;

public enum RubricResultStatus {
    ACCEPTABLE("Acceptable"),
    /** Passes like ACCEPTABLE and costs no score; it only says there are INFORMATION findings to read. */
    ACCEPTABLE_WITH_INFORMATION("Acceptable with information"),
    ACCEPTABLE_WITH_WARNINGS("Acceptable with warnings"),
    UNACCEPTABLE("Unacceptable"),
    INCONCLUSIVE("Inconclusive");

    private final String label;

    RubricResultStatus(String label) {
        this.label = label;
    }

    /** The name a person sees for this result. */
    public String getLabel() {
        return label;
    }
}
