package com.lantanagroup.link.validation.enums;

public enum RubricVersionStatus {
    DRAFT("Draft"),
    PUBLISHED("Published"),
    RETIRED("Retired");

    private final String label;

    RubricVersionStatus(String label) {
        this.label = label;
    }

    /** The name a person sees for this status. */
    public String getLabel() {
        return label;
    }
}
