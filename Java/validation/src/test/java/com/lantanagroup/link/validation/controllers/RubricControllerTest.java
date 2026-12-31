package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.RubricDryRunRequiredException;
import com.lantanagroup.link.validation.exceptions.RubricInUseException;
import com.lantanagroup.link.validation.exceptions.RubricLifecycleException;
import com.lantanagroup.link.validation.exceptions.RubricNotFoundException;
import com.lantanagroup.link.validation.exceptions.RubricVersionConflictException;
import com.lantanagroup.link.validation.exceptions.RubricVersionNotFoundException;
import com.lantanagroup.link.validation.records.RubricSearch;
import com.lantanagroup.link.validation.records.RubricVersionKey;
import com.lantanagroup.link.validation.services.RubricLifecycleService;
import com.lantanagroup.link.validation.services.RubricQueryService;
import com.lantanagroup.link.validation.services.RubricRegistryService;
import com.lantanagroup.link.validation.services.RubricCheckTestService;
import com.lantanagroup.link.validation.services.RubricSampleService;
import com.lantanagroup.link.validation.services.RubricSettingsService;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.context.annotation.Import;
import org.springframework.dao.CannotAcquireLockException;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageImpl;
import org.springframework.data.domain.Pageable;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.MvcResult;
import org.springframework.test.web.servlet.RequestBuilder;

import java.time.OffsetDateTime;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;

import static org.hamcrest.Matchers.containsString;
import static org.hamcrest.Matchers.not;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.ArgumentMatchers.isNull;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.header;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

@WebMvcTest(RubricController.class)
@AutoConfigureMockMvc(addFilters = false)
@Import(RubricRequestReader.class)
class RubricControllerTest {

    @Autowired
    private MockMvc mockMvc;

    @MockBean
    private RubricRegistryService registry;

    @MockBean
    private RubricLifecycleService lifecycle;

    @MockBean
    private RubricQueryService queries;

    @MockBean
    private RubricSettingsService settings;

    @MockBean
    private RubricSampleService samples;

    @MockBean
    private RubricCheckTestService checkTests;

    private static final String BASE = "/api/validation/rubrics";

    // A minimal, bean-validation-clean register payload (valid id, semver, one well-formed check).
    private static String validPayload(String id, String semver) {
        return """
                {
                  "id": "%s",
                  "semver": "%s",
                  "description": "Demo Rubric",
                  "owner": "qa",
                  "dimensions": ["CONFORMANCE"],
                  "scoringPolicy": { "type": "piqi-dimension-status", "rollup": "worst-of" },
                  "checks": [
                    {
                      "id": "c1",
                      "type": "FHIRPATH",
                      "dimension": "CONFORMANCE",
                      "severityOverride": "ERROR",
                      "parameters": { "expression": "Patient.name.exists()" },
                      "ordinal": 0,
                      "enabled": true
                    }
                  ]
                }
                """.formatted(id, semver);
    }

    private static RubricVersion version(String rubricId, String semver, RubricVersionStatus status) {
        return RubricVersion.builder()
                .rubricVersionId(1L)
                .rubricId(rubricId)
                .semver(semver)
                .status(status)
                .checksum("abc123")
                .createdBy("qa")
                .createdAt(OffsetDateTime.now())
                .build();
    }

    private static RubricRegistryService.RegisteredVersion created(RubricVersion version) {
        return new RubricRegistryService.RegisteredVersion(version, rubric(version.getRubricId()), true);
    }

    private static RubricRegistryService.RegisteredVersion replaced(RubricVersion version) {
        return new RubricRegistryService.RegisteredVersion(version, rubric(version.getRubricId()), false);
    }

    private static Rubric rubric(String rubricId) {
        return Rubric.builder()
                .rubricId(rubricId)
                .title("Demo Rubric")
                .owner("qa")
                .createdAt(OffsetDateTime.now())
                .updatedAt(OffsetDateTime.now())
                .build();
    }

    /**
     * Assert the observed HTTP status against the documented contract, robust to the two ways an
     * unmapped exception can surface in MockMvc: as a 500 response, or as a rethrow out of perform().
     */
    private void expectStatus(RequestBuilder rb, int expected) throws Exception {
        MvcResult result;
        try {
            result = mockMvc.perform(rb).andReturn();
        } catch (Exception ex) {
            Throwable root = ex;
            while (root.getCause() != null && root.getCause() != root) {
                root = root.getCause();
            }
            throw new AssertionError("Expected HTTP " + expected
                    + " but request handling threw (no exception->status mapping): "
                    + root.getClass().getSimpleName() + ": " + root.getMessage());
        }
        int actual = result.getResponse().getStatus();
        assertEquals(expected, actual,
                "Expected HTTP " + expected + " per documented contract but got " + actual);
        content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON).match(result);
        jsonPath("$.status").value(expected).match(result);
        jsonPath("$.traceId").isNotEmpty().match(result);
    }

    // ---------------------------------------------------------------------------------------------
    // Register a new version
    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /{rubricId}/versions  (register)")
    class Register {

        @Test
        @DisplayName("valid payload -> 201 Created with Location and DRAFT status")
        void register_valid() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0")))
                    .andExpect(status().isCreated())
                    .andExpect(header().string("Location", containsString("/piqi.core/versions/1.0.0")))
                    .andExpect(jsonPath("$.data.status").value("DRAFT"))
                    .andExpect(jsonPath("$.data.semver").value("1.0.0"));
        }

        @Test
        @DisplayName("re-registering an existing DRAFT -> 200 OK, not 201, and no Location")
        void register_replacesDraft() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(replaced(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0")))
                    .andExpect(status().isOk())
                    .andExpect(header().doesNotExist("Location"))
                    .andExpect(jsonPath("$.message").value("Rubric version draft replaced"))
                    .andExpect(jsonPath("$.data.status").value("DRAFT"))
                    .andExpect(jsonPath("$.data.semver").value("1.0.0"));
        }

        @Test
        @DisplayName("save chosen as a database deadlock victim (a save and a publish of one draft at once) -> 409 "
                + "asking to retry, not 500, and the SQL is not shown")
        void register_deadlockVictim() throws Exception {
            when(registry.register(any(), any(), any())).thenThrow(new CannotAcquireLockException(
                    "update rubric_version set checksum=? where rubric_version_id=?", new RuntimeException("deadlocked")));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0")))
                    .andExpect(status().isConflict())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                    .andExpect(jsonPath("$.status").value(409))
                    .andExpect(jsonPath("$.detail").value(GlobalExceptionHandler.RUBRIC_CONCURRENT_CHANGE))
                    .andExpect(jsonPath("$.traceId").isNotEmpty())
                    .andExpect(content().string(not(containsString("rubric_version"))));
        }

        @Test
        @DisplayName("201 body carries the rubric's current title and owner and the version's own title, owner and update audit")
        void register_returnsTitleOwnerAndUpdateAudit() throws Exception {
            RubricVersion saved = version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT);
            saved.setTitle("Version title");
            saved.setOwner("Version owner");
            saved.setUpdatedAt(OffsetDateTime.now());
            saved.setUpdatedBy("editor");
            when(registry.register(any(), any(), any())).thenReturn(created(saved));
            when(queries.getRubric("piqi.core")).thenReturn(rubric("piqi.core"));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0")))
                    .andExpect(status().isCreated())
                    .andExpect(jsonPath("$.message").value("Rubric version registered"))
                    .andExpect(jsonPath("$.data.rubricDescription").value("Demo Rubric"))
                    .andExpect(jsonPath("$.data.rubricOwner").value("qa"))
                    .andExpect(jsonPath("$.data.description").value("Version title"))
                    .andExpect(jsonPath("$.data.owner").value("Version owner"))
                    .andExpect(jsonPath("$.data.createdBy").value("qa"))
                    .andExpect(jsonPath("$.data.updatedBy").value("editor"))
                    .andExpect(jsonPath("$.data.updatedAt").exists())
                    .andExpect(jsonPath("$.data.publishedAt").doesNotExist())
                    .andExpect(jsonPath("$.data.retiredFrom").doesNotExist())
                    .andExpect(jsonPath("$.data.checkCount").doesNotExist());
        }

        @Test
        @DisplayName("leading-zero semver -> 201 with canonical Location and body, not the raw input")
        void register_leadingZeroSemverCanonicalized() throws Exception {
            // service returns the persisted (canonical) version; the controller must echo that in
            // both the Location header and the body, never the raw "01.2.0" from the request
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.2.0", RubricVersionStatus.DRAFT)));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "01.2.0")))
                    .andExpect(status().isCreated())
                    .andExpect(header().string("Location", containsString("/piqi.core/versions/1.2.0")))
                    .andExpect(jsonPath("$.data.semver").value("1.2.0"));
        }

        @Test
        @DisplayName("JSON body of just null -> 400, not 500, and nothing is saved")
        void register_jsonNullBody() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content("null"), 400);
            verifyNoInteractions(registry, lifecycle, queries);
        }

        @Test
        @DisplayName("YAML body of just ~ -> 400, not 500, and nothing is saved")
        void register_yamlNullBody() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content("~"), 400);
            verifyNoInteractions(registry, lifecycle, queries);
        }

        @Test
        @DisplayName("blank id -> 400 (bean validation)")
        void register_blankId() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("", "1.0.0")), 400);
        }

        @Test
        @DisplayName("non-semver version -> 400 (bean validation)")
        void register_badSemver() throws Exception {
            // Service stubbed to succeed: if @Pattern on semver were enforced the request would be
            // rejected with 400 *before* the service is ever called. If validation is inert it slips
            // through to a 201, which is the defect this asserts against.
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("piqi.core", "v1")), 400);
        }

        @Test
        @DisplayName("empty checks list -> 400 (bean validation)")
        void register_emptyChecks() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = """
                    { "id": "piqi.core", "semver": "1.0.0", "checks": [] }
                    """;
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("path id vs body id mismatch -> 400 (documented)")
        void register_idMismatch() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("something.else", "1.0.0")), 400);
        }

        @Test
        @DisplayName("duplicate semver -> 409 (documented)")
        void register_duplicateSemver() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenThrow(new RubricVersionConflictException("piqi.core", "1.0.0"));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("piqi.core", "1.0.0")), 409);
        }

        @Test
        @DisplayName("semantically invalid definition -> 400 (documented)")
        void register_invalidDefinition() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenThrow(new InvalidRubricDefinitionException("Invalid rubric definition",
                            List.of("checks[c1]: FHIRPATH requires parameters.expression")));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("piqi.core", "1.0.0")), 400);
        }

        @Test
        @DisplayName("unknown top-level key (typo 'cheks') -> 400 naming the property")
        void register_unknownTopLevelKey() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validPayload("piqi.core", "1.0.0").replace("\"checks\":", "\"cheks\":");
            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(containsString("unknown property 'cheks'")));
        }

        @Test
        @DisplayName("unknown key inside a check item -> 400 naming the property")
        void register_unknownCheckKey() throws Exception {
            String body = validPayload("piqi.core", "1.0.0")
                    .replace("\"ordinal\": 0,", "\"ordinal\": 0, \"severtyOverride\": \"ERROR\",");
            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(containsString("unknown property 'severtyOverride'")));
        }

        @Test
        @DisplayName("a value of the wrong type -> 400 naming where and what was expected, never converted")
        void register_wrongType() throws Exception {
            mockMvc.perform(post(BASE + "/piqi.core/versions").contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0").replace("\"ordinal\": 0,", "\"ordinal\": 0, \"weight\": \"50\",")))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.detail").value("Invalid rubric definition"))
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].weight: must be a number (got \"50\")"));
            mockMvc.perform(post(BASE + "/piqi.core/versions").contentType(MediaType.APPLICATION_JSON)
                            .content(validPayload("piqi.core", "1.0.0").replace("\"owner\": \"qa\"", "\"owner\": 42")))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("owner: must be text (got 42)"));
            mockMvc.perform(post(BASE + "/piqi.core/versions").contentType("application/yaml")
                            .content(validYamlPayload("piqi.core", "1.0.0").replace("enabled: true", "enabled: \"true\"")))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].enabled: must be true or false (got \"true\")"));
            mockMvc.perform(post(BASE + "/piqi.core/versions").contentType("application/yaml")
                            .content(validYamlPayload("piqi.core", "1.0.0").replace("ordinal: 0", "ordinal: 1.5")))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value("checks[0].ordinal: must be a whole number (got 1.5)"));

            verify(registry, never()).register(any(), any(), any());
        }

        @Test
        @DisplayName("payload over the size cap -> 400")
        void register_oversizedPayload() throws Exception {
            String body = validPayload("piqi.core", "1.0.0")
                    .replace("\"Patient.name.exists()\"",
                            "\"Patient.name.exists()\", \"failureMessage\": \"" + "x".repeat(300_000) + "\"");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("rubric id not matching the slug pattern -> 400")
        void register_badIdPattern() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            expectStatus(post(BASE + "/PIQI.Core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("PIQI.Core", "1.0.0")), 400);
            expectStatus(post(BASE + "/ab/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("ab", "1.0.0")), 400);
            expectStatus(post(BASE + "/piqi_core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(validPayload("piqi_core", "1.0.0")), 400);
        }

        @Test
        @DisplayName("missing dimensions -> 400 (dimensions are required)")
        void register_missingDimensions() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validPayload("piqi.core", "1.0.0")
                    .replace("\"dimensions\": [\"CONFORMANCE\"],", "");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("negative ordinal -> 400")
        void register_negativeOrdinal() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validPayload("piqi.core", "1.0.0").replace("\"ordinal\": 0", "\"ordinal\": -1");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("YAML: unknown top-level key -> 400 naming the property")
        void register_yamlUnknownTopLevelKey() throws Exception {
            String body = validYamlPayload("piqi.core", "1.0.0").replace("checks:", "cheks:");
            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType("application/yaml")
                            .content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.errors[0]").value(containsString("unknown property 'cheks'")));
        }

        @Test
        @DisplayName("title longer than 600 chars -> 400 (bean validation, not a SQL truncation 500)")
        void register_titleTooLong() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = """
                    {
                      "id": "piqi.core",
                      "semver": "1.0.0",
                      "description": "%s",
                      "checks": [
                        { "id": "c1", "type": "FHIRPATH", "dimension": "CONFORMANCE",
                          "parameters": { "expression": "Patient.name.exists()" }, "ordinal": 0, "enabled": true }
                      ]
                    }
                    """.formatted("x".repeat(601));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("dimension outside the defined PiqiDimension set -> 400")
        void register_unknownDimension() throws Exception {
            String body = validPayload("piqi.core", "1.0.0")
                    .replace("\"CONFORMANCE\"", "\"NOT_A_DIMENSION\"");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("malformed JSON body -> 400")
        void register_malformedJson() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content("{ not json "), 400);
        }

        // A YAML rendering of validPayload(); authored with comments to prove the raw source
        // (not a re-serialization) is what reaches the service.
        private static String validYamlPayload(String id, String semver) {
            return """
                    # demo rubric authored in YAML
                    id: %s
                    semver: "%s"
                    description: Demo Rubric
                    owner: qa
                    dimensions:
                      - CONFORMANCE
                    scoringPolicy:
                      type: piqi-dimension-status
                      rollup: worst-of
                    checks:
                      - id: c1
                        type: FHIRPATH
                        dimension: CONFORMANCE
                        severityOverride: ERROR
                        parameters:
                          expression: Patient.name.exists()
                        ordinal: 0
                        enabled: true
                    """.formatted(id, semver);
        }

        @Test
        @DisplayName("valid YAML payload -> 201 Created (parsed same as JSON, not persisted as YAML)")
        void register_validYaml() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));

            mockMvc.perform(post(BASE + "/piqi.core/versions")
                            .contentType("application/yaml")
                            .content(validYamlPayload("piqi.core", "1.0.0")))
                    .andExpect(status().isCreated())
                    .andExpect(header().string("Location", containsString("/piqi.core/versions/1.0.0")))
                    .andExpect(jsonPath("$.data.status").value("DRAFT"));
        }

        @Test
        @DisplayName("YAML with title longer than 600 chars -> 400 (bean validation)")
        void register_yamlTitleTooLong() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validYamlPayload("piqi.core", "1.0.0")
                    .replace("description: Demo Rubric", "description: " + "x".repeat(601));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content(body), 400);
        }

        @Test
        @DisplayName("YAML with a dimension outside the defined PiqiDimension set -> 400")
        void register_yamlUnknownDimension() throws Exception {
            String body = validYamlPayload("piqi.core", "1.0.0")
                    .replace("- CONFORMANCE", "- NOT_A_DIMENSION");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content(body), 400);
        }

        @Test
        @DisplayName("YAML with invalid fields -> 400 (bean validation still applies)")
        void register_yamlBadSemver() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content(validYamlPayload("piqi.core", "v1")), 400);
        }

        @Test
        @DisplayName("malformed YAML body -> 400")
        void register_malformedYaml() throws Exception {
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content("checks: [ {id: c1, type: ["), 400);
        }

        @Test
        @DisplayName("duplicate JSON key -> 400 (strict duplicate detection, not silent last-value-wins)")
        void register_duplicateJsonKey() throws Exception {
            // stub success so a 201 here would prove the duplicate slipped through as last-value-wins
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validPayload("piqi.core", "1.0.0")
                    .replace("\"owner\": \"qa\",", "\"owner\": \"qa\",\n  \"owner\": \"other\",");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType(MediaType.APPLICATION_JSON)
                    .content(body), 400);
        }

        @Test
        @DisplayName("duplicate YAML key -> 400 (strict duplicate detection)")
        void register_duplicateYamlKey() throws Exception {
            when(registry.register(any(), any(), any()))
                    .thenReturn(created(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT)));
            String body = validYamlPayload("piqi.core", "1.0.0")
                    .replace("owner: qa", "owner: qa\nowner: other");
            expectStatus(post(BASE + "/piqi.core/versions")
                    .contentType("application/yaml")
                    .content(body), 400);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Publish
    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /{rubricId}/versions/{semver}/$publish")
    class Publish {

        @Test
        @DisplayName("draft -> 200 PUBLISHED")
        void publish_valid() throws Exception {
            when(lifecycle.publish(eq("piqi.core"), eq("1.0.0"), any()))
                    .thenReturn(version("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED));
            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$publish"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.status").value("PUBLISHED"));
        }

        @Test
        @DisplayName("unknown version -> 404 (documented)")
        void publish_notFound() throws Exception {
            when(lifecycle.publish(any(), any(), any()))
                    .thenThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"));
            expectStatus(post(BASE + "/piqi.core/versions/9.9.9/$publish"), 404);
        }

        @Test
        @DisplayName("already published/retired -> 409 (documented)")
        void publish_wrongState() throws Exception {
            when(lifecycle.publish(any(), any(), any()))
                    .thenThrow(new RubricLifecycleException("piqi.core", "1.0.0",
                            RubricVersionStatus.PUBLISHED, "publish"));
            expectStatus(post(BASE + "/piqi.core/versions/1.0.0/$publish"), 409);
        }

        @Test
        @DisplayName("publish chosen as a database deadlock victim -> 409 asking to retry, not 500")
        void publish_deadlockVictim() throws Exception {
            when(lifecycle.publish(any(), any(), any())).thenThrow(new CannotAcquireLockException(
                    "update rubric_version set status=? where rubric_version_id=?", new RuntimeException("deadlocked")));

            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$publish"))
                    .andExpect(status().isConflict())
                    .andExpect(jsonPath("$.status").value(409))
                    .andExpect(jsonPath("$.detail").value(GlobalExceptionHandler.RUBRIC_CONCURRENT_CHANGE))
                    .andExpect(content().string(not(containsString("rubric_version"))));
        }

        @Test
        @DisplayName("dry-run enforcement blocks publish -> 409 (documented)")
        void publish_dryRunRequired() throws Exception {
            when(lifecycle.publish(any(), any(), any()))
                    .thenThrow(new RubricDryRunRequiredException("piqi.core", "1.0.0"));
            expectStatus(post(BASE + "/piqi.core/versions/1.0.0/$publish"), 409);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Retire
    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("POST /{rubricId}/versions/{semver}/$retire")
    class Retire {

        @Test
        @DisplayName("published -> 200 RETIRED")
        void retire_valid() throws Exception {
            when(lifecycle.retire(eq("piqi.core"), eq("1.0.0"), any()))
                    .thenReturn(version("piqi.core", "1.0.0", RubricVersionStatus.RETIRED));
            mockMvc.perform(post(BASE + "/piqi.core/versions/1.0.0/$retire"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.status").value("RETIRED"));
        }

        @Test
        @DisplayName("unknown version -> 404 (documented)")
        void retire_notFound() throws Exception {
            when(lifecycle.retire(any(), any(), any()))
                    .thenThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"));
            expectStatus(post(BASE + "/piqi.core/versions/9.9.9/$retire"), 404);
        }

        @Test
        @DisplayName("already retired -> 409 (documented)")
        void retire_wrongState() throws Exception {
            when(lifecycle.retire(any(), any(), any()))
                    .thenThrow(new RubricLifecycleException("piqi.core", "1.0.0",
                            RubricVersionStatus.RETIRED, "retire"));
            expectStatus(post(BASE + "/piqi.core/versions/1.0.0/$retire"), 409);
        }

        @Test
        @DisplayName("only published version of the pipeline rubric -> 409 (documented)")
        void retire_pipelineRubricInUse() throws Exception {
            when(lifecycle.retire(any(), any(), any()))
                    .thenThrow(new RubricInUseException("piqi.core", "1.0.0"));
            expectStatus(post(BASE + "/piqi.core/versions/1.0.0/$retire"), 409);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Reads
    // ---------------------------------------------------------------------------------------------
    @Nested
    @DisplayName("GET reads")
    class Reads {

        @Test
        @DisplayName("list rubrics -> 200 paged envelope")
        void listRubrics() throws Exception {
            Page<Rubric> page = new PageImpl<>(List.of(rubric("piqi.core")), Pageable.ofSize(20), 1);
            when(queries.searchRubrics(eq(RubricSearch.ANY), any())).thenReturn(page);
            when(queries.versionsByRubricId(any(), isNull()))
                    .thenReturn(Map.of("piqi.core", List.of(version("piqi.core", "1.0.0", RubricVersionStatus.DRAFT))));

            mockMvc.perform(get(BASE))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.content[0].rubricId").value("piqi.core"));
        }

        @Test
        @DisplayName("list rubrics filtered by status -> 200, filter passed through")
        void listRubrics_statusFilter() throws Exception {
            Page<Rubric> page = new PageImpl<>(List.of(rubric("piqi.core")), Pageable.ofSize(20), 1);
            when(queries.searchRubrics(eq(new RubricSearch(RubricVersionStatus.PUBLISHED, null, null)), any())).thenReturn(page);
            when(queries.versionsByRubricId(any(), eq(RubricVersionStatus.PUBLISHED)))
                    .thenReturn(Map.of("piqi.core", List.of(version("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED))));

            mockMvc.perform(get(BASE + "?status=PUBLISHED"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.content[0].rubricId").value("piqi.core"))
                    .andExpect(jsonPath("$.data.content[0].versions[0].status").value("PUBLISHED"));
        }

        @Test
        @DisplayName("list rubrics with an invalid status value -> 400")
        void listRubrics_invalidStatus() throws Exception {
            expectStatus(get(BASE + "?status=NOPE"), 400);
        }

        @Test
        @DisplayName("get rubric -> 200")
        void getRubric() throws Exception {
            when(queries.getRubric("piqi.core")).thenReturn(rubric("piqi.core"));
            when(queries.latestPublishedSemver("piqi.core")).thenReturn(Optional.of("1.0.0"));
            when(queries.listVersions("piqi.core", null))
                    .thenReturn(List.of(version("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED)));

            mockMvc.perform(get(BASE + "/piqi.core"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data.rubricId").value("piqi.core"));
        }

        @Test
        @DisplayName("get unknown rubric -> 404 (documented)")
        void getRubric_notFound() throws Exception {
            when(queries.getRubric("nope")).thenThrow(new RubricNotFoundException("nope"));
            expectStatus(get(BASE + "/nope"), 404);
        }

        @Test
        @DisplayName("list versions (filtered) -> 200")
        void listVersions() throws Exception {
            when(queries.listVersions(eq("piqi.core"), any()))
                    .thenReturn(List.of(version("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED)));
            mockMvc.perform(get(BASE + "/piqi.core/versions").param("status", "PUBLISHED"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data[0].semver").value("1.0.0"));
        }

        @Test
        @DisplayName("list versions reports each version's own state (DRAFT/PUBLISHED/RETIRED)")
        void listVersions_carriesStatusPerVersion() throws Exception {
            // Service returns newest-first, mixed states.
            when(queries.listVersions(eq("piqi.core"), isNull())).thenReturn(List.of(
                    version("piqi.core", "2.0.0", RubricVersionStatus.DRAFT),
                    version("piqi.core", "1.1.0", RubricVersionStatus.PUBLISHED),
                    version("piqi.core", "1.0.0", RubricVersionStatus.RETIRED)
            ));
            mockMvc.perform(get(BASE + "/piqi.core/versions"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.data[0].semver").value("2.0.0"))
                    .andExpect(jsonPath("$.data[0].status").value("DRAFT"))
                    .andExpect(jsonPath("$.data[1].semver").value("1.1.0"))
                    .andExpect(jsonPath("$.data[1].status").value("PUBLISHED"))
                    .andExpect(jsonPath("$.data[2].semver").value("1.0.0"))
                    .andExpect(jsonPath("$.data[2].status").value("RETIRED"));
        }

        @Test
        @DisplayName("list versions for unknown rubric -> 404 (documented)")
        void listVersions_notFound() throws Exception {
            when(queries.listVersions(eq("nope"), isNull()))
                    .thenThrow(new RubricNotFoundException("nope"));
            expectStatus(get(BASE + "/nope/versions"), 404);
        }

        @Test
        @DisplayName("get version -> 200")
        void getVersion() throws Exception {
            RubricVersion v = version("piqi.core", "1.0.0", RubricVersionStatus.PUBLISHED);
            v.setTitle("Core v1");
            v.setOwner("Team A");
            v.setUpdatedBy("editor");
            when(queries.getVersion("piqi.core", "1.0.0")).thenReturn(v);
            when(queries.getRubric("piqi.core")).thenReturn(Rubric.builder()
                    .rubricId("piqi.core").title("Core").owner("Team B").build());
            when(queries.listVersionKeys("piqi.core")).thenReturn(List.of(
                    new RubricVersionKey("1.1.0", RubricVersionStatus.DRAFT),
                    new RubricVersionKey("1.0.0", RubricVersionStatus.PUBLISHED)));
            mockMvc.perform(get(BASE + "/piqi.core/versions/1.0.0"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric version fetched successfully"))
                    .andExpect(jsonPath("$.data.rubricVersions.length()").value(2))
                    .andExpect(jsonPath("$.data.rubricVersions[0].semver").value("1.1.0"))
                    .andExpect(jsonPath("$.data.rubricVersions[0].status").value("DRAFT"))
                    .andExpect(jsonPath("$.data.rubricVersions[1].semver").value("1.0.0"))
                    .andExpect(jsonPath("$.data.rubricVersions[1].status").value("PUBLISHED"))
                    .andExpect(jsonPath("$.data.semver").value("1.0.0"))
                    .andExpect(jsonPath("$.data.rubricDescription").value("Core"))
                    .andExpect(jsonPath("$.data.rubricOwner").value("Team B"))
                    .andExpect(jsonPath("$.data.description").value("Core v1"))
                    .andExpect(jsonPath("$.data.owner").value("Team A"))
                    .andExpect(jsonPath("$.data.updatedBy").value("editor"))
                    .andExpect(jsonPath("$.data.retiredFrom").doesNotExist());
        }

        @Test
        @DisplayName("get unknown version -> 404 (documented)")
        void getVersion_notFound() throws Exception {
            when(queries.getVersion("piqi.core", "9.9.9"))
                    .thenThrow(new RubricVersionNotFoundException("piqi.core", "9.9.9"));
            expectStatus(get(BASE + "/piqi.core/versions/9.9.9"), 404);
        }

        @Test
        @DisplayName("lifecycle events -> 200")
        void listEvents() throws Exception {
            when(queries.listLifecycleEvents("piqi.core")).thenReturn(List.of());
            mockMvc.perform(get(BASE + "/piqi.core/events"))
                    .andExpect(status().isOk());
        }

        @Test
        @DisplayName("lifecycle events for unknown rubric -> 404 (documented)")
        void listEvents_notFound() throws Exception {
            when(queries.listLifecycleEvents("nope")).thenThrow(new RubricNotFoundException("nope"));
            expectStatus(get(BASE + "/nope/events"), 404);
        }
    }
}
