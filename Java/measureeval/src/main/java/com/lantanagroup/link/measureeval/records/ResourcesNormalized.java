package com.lantanagroup.link.measureeval.records;

import com.fasterxml.jackson.databind.annotation.JsonDeserialize;
import com.lantanagroup.link.shared.serdes.FhirIdDeserializer;
import lombok.Getter;
import lombok.Setter;

/** The message key is the facility id alone, so the patient travels in the value. */
@Getter
@Setter
public class ResourcesNormalized extends AbstractResourceRecord {
    @JsonDeserialize(using = FhirIdDeserializer.class)
    private String patientId;
}
