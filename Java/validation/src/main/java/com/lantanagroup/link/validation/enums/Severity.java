package com.lantanagroup.link.validation.enums;

public enum Severity {
    ERROR("Error"),
    WARNING("Warning"),
    INFORMATION("Information");

    private final String label;

    Severity(String label) {
        this.label = label;
    }

    /** The name a person sees for this severity. */
    public String getLabel() {
        return label;
    }
}
