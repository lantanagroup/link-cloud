package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.Observation;
import org.hl7.fhir.r4.model.Patient;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.boot.test.system.CapturedOutput;
import org.springframework.boot.test.system.OutputCaptureExtension;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;

/**
 * The FHIR resource a test of checks runs against: the text of a JSON or YAML file sent with the checks, and the
 * stored sample.
 */
@ExtendWith(OutputCaptureExtension.class)
class CheckTestInputReaderTest {

    private static final FhirContext FHIR_CONTEXT = FhirContext.forR4Cached();

    private final CheckTestInputReader reader =
            new CheckTestInputReader(FHIR_CONTEXT, RubricSampleService.DEFAULT_MAX_BYTES);

    private static final String PATIENT_JSON = """
            {"resourceType":"Patient","id":"p1","gender":"male","birthDate":"1980-02-03"}""";

    private static final String PATIENT_YAML = """
            # a patient, as YAML
            resourceType: Patient
            id: p1
            gender: male
            birthDate: 1980-02-03
            """;

    private void assertRefused(String text, String error) {
        assertThatThrownBy(() -> reader.readSent(text))
                .isInstanceOf(InvalidRubricRequestException.class)
                .hasMessage(CheckTestInputReader.INVALID_BUNDLE)
                .satisfies(e -> assertThat(((InvalidRubricRequestException) e).getErrors()).containsExactly(error));
    }

    @Nested
    @DisplayName("a resource sent as JSON or YAML")
    class Sent {

        @Test
        @DisplayName("JSON is read as FHIR")
        void json() {
            IBaseResource resource = reader.readSent(PATIENT_JSON);

            assertThat(resource).isInstanceOfSatisfying(Patient.class, p -> {
                assertThat(p.getIdPart()).isEqualTo("p1");
                assertThat(p.getGender().toCode()).isEqualTo("male");
            });
        }

        @Test
        @DisplayName("YAML is read as the FHIR JSON it stands for, an unquoted date included")
        void yaml() {
            IBaseResource resource = reader.readSent(PATIENT_YAML);

            assertThat(resource).isInstanceOfSatisfying(Patient.class, p -> {
                assertThat(p.getIdPart()).isEqualTo("p1");
                assertThat(p.getGender().toCode()).isEqualTo("male");
                assertThat(p.getBirthDateElement().getValueAsString()).isEqualTo("1980-02-03");
            });
        }

        @Test
        @DisplayName("a YAML decimal keeps its digits as written: 37.50 stays 37.50")
        void yamlDecimal() {
            IBaseResource resource = reader.readSent("""
                    resourceType: Observation
                    status: final
                    code: {text: temperature}
                    valueQuantity: {value: 37.50, unit: C}
                    """);

            assertThat(resource).isInstanceOfSatisfying(Observation.class, o ->
                    assertThat(o.getValueQuantity().getValueElement().getValueAsString()).isEqualTo("37.50"));
        }

        @Test
        @DisplayName("a byte order mark and white space before the text are allowed")
        void bomAndWhiteSpace() {
            assertThat(reader.readSent("\uFEFF \n\t" + PATIENT_JSON)).isInstanceOf(Patient.class);
            assertThat(reader.readSent("\uFEFF\n" + PATIENT_YAML)).isInstanceOf(Patient.class);
        }

        @Test
        @DisplayName("any resource type is taken: a Bundle keeps its entries")
        void bundle() {
            IBaseResource resource = reader.readSent("""
                    resourceType: Bundle
                    type: collection
                    entry:
                      - resource: {resourceType: Patient, id: p1}
                      - resource: {resourceType: Observation, id: o1, status: final, code: {text: x}}
                    """);

            assertThat(resource).isInstanceOfSatisfying(Bundle.class, b -> assertThat(b.getEntry()).hasSize(2));
        }

        @Test
        @DisplayName("an element FHIR does not define is ignored, as for the stored sample, and nothing is logged")
        void unknownElement(CapturedOutput output) {
            IBaseResource resource = reader.readSent("""
                    {"resourceType":"Patient","id":"p1","nickname":"Confidential Person"}""");

            assertThat(resource).isInstanceOf(Patient.class);
            assertThat(output.getAll()).doesNotContain("Confidential").doesNotContain("nickname");
        }

        @Test
        @DisplayName("YAML larger than the YAML reader's own 3 MB limit is read: the request's limit is the one that applies")
        void largeYaml() {
            StringBuilder yaml = new StringBuilder("resourceType: Bundle\ntype: collection\nentry:\n");
            String entry = "  - resource: {resourceType: Patient, id: p%d, gender: female}\n";
            for (int i = 0; yaml.length() < 4 * 1024 * 1024; i++) {
                yaml.append(entry.formatted(i));
            }

            assertThat(reader.readSent(yaml.toString())).isInstanceOfSatisfying(Bundle.class,
                    b -> assertThat(b.getEntry()).hasSizeGreaterThan(50_000));
        }
    }

    @Nested
    @DisplayName("a resource sent that cannot be used is a 400 that says why and never quotes it")
    class Refused {

        @ParameterizedTest
        @ValueSource(strings = {"", "   ", "\n\t", "\uFEFF"})
        @DisplayName("blank text")
        void blank(String text) {
            assertRefused(text, "bundle: must not be blank");
        }

        @Test
        @DisplayName("JSON that is not well-formed, with where it stopped")
        void malformedJson() {
            assertThatThrownBy(() -> reader.readSent("{\"resourceType\":\"Patient\",\n\"name\": Confidential}"))
                    .isInstanceOfSatisfying(InvalidRubricRequestException.class, e ->
                            assertThat(e.getErrors()).singleElement().asString()
                                    .startsWith("bundle: could not be read as JSON at line 2, column ")
                                    .doesNotContain("Confidential"));
        }

        @Test
        @DisplayName("YAML that is not well-formed")
        void malformedYaml() {
            assertThatThrownBy(() -> reader.readSent("resourceType: Patient\nname: [Confidential\n"))
                    .isInstanceOfSatisfying(InvalidRubricRequestException.class, e ->
                            assertThat(e.getErrors()).singleElement().asString()
                                    .startsWith("bundle: could not be read as YAML")
                                    .doesNotContain("Confidential"));
        }

        @ParameterizedTest
        @ValueSource(strings = {
                "{\"resourceType\":\"Patient\",\"id\":\"a\",\"id\":\"b\"}",
                "{\"resourceType\":\"Patient\"} {\"resourceType\":\"Patient\"}"})
        @DisplayName("JSON with a key twice, or with more after the resource")
        void jsonKeyTwiceOrMore(String text) {
            assertThatThrownBy(() -> reader.readSent(text))
                    .isInstanceOfSatisfying(InvalidRubricRequestException.class, e ->
                            assertThat(e.getErrors()).singleElement().asString()
                                    .startsWith("bundle: could not be read as JSON"));
        }

        @ParameterizedTest
        @ValueSource(strings = {
                "resourceType: Patient\nid: a\nid: b\n",
                "resourceType: Patient\n---\nresourceType: Patient\n"})
        @DisplayName("YAML with a key twice, or with a second document")
        void yamlKeyTwiceOrMore(String text) {
            assertThatThrownBy(() -> reader.readSent(text))
                    .isInstanceOfSatisfying(InvalidRubricRequestException.class, e ->
                            assertThat(e.getErrors()).singleElement().asString()
                                    .startsWith("bundle: could not be read as YAML"));
        }

        @ParameterizedTest
        @ValueSource(strings = {"[{\"resourceType\":\"Patient\"}]", "- resourceType: Patient", "Confidential Person",
                "42", "null"})
        @DisplayName("text that is not one object")
        void notAnObject(String text) {
            assertRefused(text, "bundle: must be one FHIR resource: a JSON or YAML object");
        }

        @ParameterizedTest
        @ValueSource(strings = {"{\"id\":\"p1\"}", "{\"resourceType\":7}", "{\"resourceType\":\" \"}",
                "resourceType: {name: Patient}"})
        @DisplayName("no resourceType, or one that is not text")
        void noResourceType(String text) {
            assertRefused(text, "bundle: resourceType is required");
        }

        @Test
        @DisplayName("a resourceType FHIR R4 does not have")
        void unknownResourceType() {
            assertRefused("{\"resourceType\":\"ConfidentialThing\"}",
                    "bundle: resourceType is not a FHIR R4 resource type");
        }

        @Test
        @DisplayName("a value FHIR cannot take, such as a date that is not a date")
        void invalidValue(CapturedOutput output) {
            assertRefused("{\"resourceType\":\"Patient\",\"birthDate\":\"Confidential\"}",
                    "bundle: is not a FHIR R4 resource that can be read");
            assertThat(output.getAll()).doesNotContain("Confidential");
        }
    }

    @Nested
    @DisplayName("the stored sample")
    class Sample {

        @Test
        @DisplayName("is read as FHIR")
        void read() {
            assertThat(reader.readSample(PATIENT_JSON)).isInstanceOf(Patient.class);
        }

        @Test
        @DisplayName("that is not FHIR is a server problem that does not quote it")
        void notFhir() {
            assertThatThrownBy(() -> reader.readSample("{\"resourceType\":\"NotAThing\",\"note\":\"Confidential\"}"))
                    .isInstanceOf(IllegalStateException.class)
                    .hasMessageStartingWith("The rubric sample is not FHIR that can be parsed (")
                    .hasMessageNotContaining("Confidential");
        }
    }
}
