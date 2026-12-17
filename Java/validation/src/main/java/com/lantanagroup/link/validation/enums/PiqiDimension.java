package com.lantanagroup.link.validation.enums;

public enum PiqiDimension {
    CONFORMANCE("Conformance", "Data follows the structure and rules of the FHIR profiles it claims."),
    TERMINOLOGY("Terminology", "Codes come from the expected code systems and value sets."),
    COMPLETENESS("Completeness", "Required and expected data is present."),
    PLAUSIBILITY("Plausibility", "Values are believable and consistent with each other."),
    CURRENCY("Currency", "Data is recent enough to be relied on.");

    private final String label;
    private final String description;

    PiqiDimension(String label, String description) {
        this.label = label;
        this.description = description;
    }

    /** The name a person sees for this dimension. */
    public String getLabel() {
        return label;
    }

    /** One sentence on what this dimension measures. */
    public String getDescription() {
        return description;
    }
}
