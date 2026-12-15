package com.lantanagroup.link.measureeval.utils;

import ca.uhn.fhir.context.FhirContext;
import org.hl7.fhir.r4.model.Address;
import org.hl7.fhir.r4.model.HumanName;
import org.hl7.fhir.r4.model.Location;
import org.hl7.fhir.r4.model.MedicationRequest;
import org.hl7.fhir.r4.model.Observation;
import org.hl7.fhir.r4.model.Patient;
import org.hl7.fhir.r4.model.PrimitiveType;
import org.hl7.fhir.r4.model.Resource;
import org.hl7.fhir.r4.model.StringType;
import org.junit.jupiter.api.Test;

import java.util.List;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertSame;
import static org.junit.jupiter.api.Assertions.assertTrue;

class EmptyListEntryRemoverTests {
    private static final FhirContext fhirContext = FhirContext.forR4Cached();

    private static <T extends Resource> T parse(Class<T> type, String json) {
        return fhirContext.newJsonParser().parseResource(type, json);
    }

    private static List<String> values(List<? extends PrimitiveType<?>> primitives) {
        return primitives.stream()
                .map(PrimitiveType::getValueAsString)
                .toList();
    }

    @Test
    void removeFrom_blankEmptyAndNullEntries_removesThem() {
        Patient patient = parse(Patient.class, """
                {"resourceType":"Patient","id":"p1",
                 "name":[{"family":"Doe","given":["Jane"," ","",null,"Ann"]}],
                 "address":[{"line":["1 Main St","  "]}]}
                """);

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, patient);

        assertEquals(4, removed);
        assertEquals(List.of("Jane", "Ann"), values(patient.getNameFirstRep().getGiven()));
        assertEquals(List.of("1 Main St"), values(patient.getAddressFirstRep().getLine()));
    }

    @Test
    void removeFrom_emptyEntryWithAnExtensionOrId_keepsIt() {
        Patient patient = parse(Patient.class, """
                {"resourceType":"Patient","id":"p1",
                 "name":[{"given":["Jane","",""],
                          "_given":[null,
                                    {"extension":[{"url":"http://example.org/reason","valueCode":"masked"}]},
                                    {"id":"g3"}]}]}
                """);

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, patient);

        assertEquals(0, removed);
        assertEquals(3, patient.getNameFirstRep().getGiven().size());
    }

    @Test
    void removeFrom_blankSingleValuedElement_leavesIt() {
        Patient patient = parse(Patient.class, """
                {"resourceType":"Patient","id":"p1","name":[{"family":" ","given":["Jane"]}]}
                """);
        StringType family = patient.getNameFirstRep().getFamilyElement();
        String familyValue = family.getValue();

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, patient);

        assertEquals(0, removed);
        assertSame(family, patient.getNameFirstRep().getFamilyElement());
        assertEquals(familyValue, family.getValue());
    }

    @Test
    void removeFrom_entriesInBackboneElementsAndContainedResources_removesThem() {
        MedicationRequest request = parse(MedicationRequest.class, """
                {"resourceType":"MedicationRequest","id":"mr1","status":"active","intent":"order",
                 "contained":[{"resourceType":"Location","id":"l1","alias":["ICU",""]}],
                 "dosageInstruction":[{"timing":{"event":["2022-01-01T08:00:00Z",null]}}]}
                """);

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, request);

        assertEquals(2, removed);
        Location location = (Location) request.getContained().get(0);
        assertEquals(List.of("ICU"), values(location.getAlias()));
        assertEquals(1, request.getDosageInstructionFirstRep().getTiming().getEvent().size());
    }

    @Test
    void removeFrom_entriesInExtensionsAndChoiceElements_removesThem() {
        Observation observation = parse(Observation.class, """
                {"resourceType":"Observation","id":"o1","status":"final","code":{"text":"x"},
                 "extension":[{"url":"http://example.org/n","valueHumanName":{"given":["A",""]}}],
                 "modifierExtension":[{"url":"http://example.org/m",
                     "extension":[{"url":"a","valueAddress":{"line":["1"," "]}}]}],
                 "effectiveTiming":{"event":["2022-01-01",null]}}
                """);

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, observation);

        assertEquals(3, removed);
        HumanName name = (HumanName) observation.getExtension().get(0).getValue();
        assertEquals(List.of("A"), values(name.getGiven()));
        Address address = (Address) observation.getModifierExtension().get(0).getExtension().get(0).getValue();
        assertEquals(List.of("1"), values(address.getLine()));
        assertEquals(1, observation.getEffectiveTiming().getEvent().size());
    }

    @Test
    void removeFrom_noEmptyEntries_changesNothing() {
        String json = """
                {"resourceType":"Patient","id":"p1","name":[{"family":"Doe","given":["Jane","Ann"]}],
                 "address":[{"line":["1 Main St","Apt 2"]}]}
                """;
        Patient patient = parse(Patient.class, json);

        int removed = EmptyListEntryRemover.removeFrom(fhirContext, patient);

        assertEquals(0, removed);
        assertTrue(patient.equalsDeep(parse(Patient.class, json)));
    }
}
