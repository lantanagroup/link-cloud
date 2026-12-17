package com.lantanagroup.link.validation.enums;

public enum CheckType {
    FHIR_CONFORMANCE("FHIR conformance", "Validates a resource against FHIR profiles."),
    TERMINOLOGY("Terminology", "Checks that codes are valid in their code systems."),
    FHIRPATH("FHIRPath", "Evaluates a FHIRPath expression against the resource."),
    VALUESET("Value set", "Checks that a code is in a value set."),
    PLAUSIBILITY("Plausibility", "Checks that a value is believable, using a FHIRPath expression."),
    COMPLETENESS("Completeness", "Checks that expected data is present, using a FHIRPath expression."),
    CURRENCY("Currency", "Checks that data is recent enough, using a FHIRPath expression."),
    CUSTOM("Custom", "Runs a check supplied by a plug-in.");

    private final String label;
    private final String description;

    CheckType(String label, String description) {
        this.label = label;
        this.description = description;
    }

    /** The name a person sees for this type. */
    public String getLabel() {
        return label;
    }

    /** One sentence on what a check of this type does. */
    public String getDescription() {
        return description;
    }
}
