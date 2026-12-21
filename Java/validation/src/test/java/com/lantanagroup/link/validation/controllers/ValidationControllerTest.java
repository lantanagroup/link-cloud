package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.shared.http.ApiProblems;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import com.lantanagroup.link.validation.services.CategorizationService;
import com.lantanagroup.link.validation.services.PreQualService;
import com.lantanagroup.link.validation.services.RubricExecutionService;
import com.lantanagroup.link.validation.services.ValidationService;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.dao.CannotAcquireLockException;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;

import java.util.UUID;

import static org.hamcrest.Matchers.containsString;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.ArgumentMatchers.isNull;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.post;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * Covers the {@code ApiResponse} envelope on the two v2 rubric validation endpoints ({@code $rubric-validate},
 * {@code $dry-run}) and the {@link GlobalExceptionHandler} error paths that apply to them. The
 * legacy endpoints ({@code /$validate}, {@code /$categorize}, pre-qual) intentionally keep Spring's
 * default responses and are out of scope here.
 */
@WebMvcTest(ValidationController.class)
@AutoConfigureMockMvc(addFilters = false)
class ValidationControllerTest {

    private static final String BASE = "/api/validation";

    @Autowired
    private MockMvc mockMvc;

    @MockBean
    private ReportRetentionGuard retentionGuard;

    @MockBean
    private FhirContext fhirContext;

    @MockBean
    private ValidationService validationService;

    @MockBean
    private CategorizationService categorizationService;

    @MockBean
    private ResultRepository resultRepository;

    @MockBean
    private PreQualService preQualService;

    @MockBean
    private RubricExecutionService rubricExecutionService;

    @Nested
    @DisplayName("POST /v2/rubrics/{rubricId}/$rubric-validate")
    class Evaluate {

        @Test
        @DisplayName("valid request -> 200, envelope wraps the rubric validation envelope under data")
        void evaluate_valid() throws Exception {
            UUID requestId = UUID.randomUUID();
            ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                    .requestId(requestId)
                    .rubricId("piqi.core")
                    .rubricVersion("1.0.0")
                    .status(RubricResultStatus.ACCEPTABLE)
                    .build();
            when(rubricExecutionService.evaluate(eq("piqi.core"), isNull(), any(), eq(true), isNull()))
                    .thenReturn(envelope);

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content("{\"payload\": {\"resourceType\": \"Patient\"}}"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric validation completed"))
                    .andExpect(jsonPath("$.data.requestId").value(requestId.toString()))
                    .andExpect(jsonPath("$.data.rubricId").value("piqi.core"));
        }

        @Test
        @DisplayName("missing payload returns 400 Problem Details with validation errors")
        void evaluate_missingPayload() throws Exception {
            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content("{}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                    .andExpect(jsonPath("$.status").value(400))
                    .andExpect(jsonPath("$.traceId").isNotEmpty())
                    .andExpect(jsonPath("$.detail").value("Request validation failed"))
                    .andExpect(jsonPath("$.errors[0]").value("payload: must not be null"));
        }

        @Test
        @DisplayName("duplicate JSON key in payload returns 400 Problem Details")
        void evaluate_duplicateKeyRejected() throws Exception {
            // Same object carries "telecom" twice: the lenient default would keep the last and drop the
            // first (with its invalid entry), passing as ACCEPTABLE. It must be a hard 400 instead.
            String body = "{\"payload\": {\"resourceType\": \"Patient\","
                    + "\"telecom\": [{\"system\": \"telecom\", \"value\": \"x@y.com\"}],"
                    + "\"telecom\": [{\"system\": \"email\", \"value\": \"x@y.com\"}]}}";

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(body))
                    .andExpect(status().isBadRequest())
                    .andExpect(jsonPath("$.status").value(400))
                    .andExpect(jsonPath("$.detail", containsString("Duplicate field")))
                    .andExpect(jsonPath("$.data").doesNotExist());
        }

        @Test
        @DisplayName("legitimate Bundle with two Encounter entries -> not rejected (repeated objects in an array are fine)")
        void evaluate_repeatedResourcesInArrayAllowed() throws Exception {
            when(rubricExecutionService.evaluate(eq("piqi.core"), isNull(), any(), eq(true), isNull()))
                    .thenReturn(ValidationResultEnvelope.builder()
                            .requestId(UUID.randomUUID())
                            .rubricId("piqi.core")
                            .rubricVersion("1.0.0")
                            .status(RubricResultStatus.ACCEPTABLE)
                            .build());

            String body = "{\"payload\": {\"resourceType\": \"Bundle\", \"type\": \"collection\", \"entry\": ["
                    + "{\"resource\": {\"resourceType\": \"Encounter\", \"id\": \"enc-1\"}},"
                    + "{\"resource\": {\"resourceType\": \"Encounter\", \"id\": \"enc-2\"}}]}}";

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content(body))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Rubric validation completed"));
        }

        @Test
        @DisplayName("a database deadlock outside the rubric APIs stays a redacted 500; only rubric APIs answer it with 409")
        void evaluate_deadlockStays500() throws Exception {
            when(rubricExecutionService.evaluate(eq("piqi.core"), isNull(), any(), eq(true), isNull()))
                    .thenThrow(new CannotAcquireLockException("insert into rubric_result", new RuntimeException("deadlocked")));

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content("{\"payload\": {\"resourceType\": \"Patient\"}}"))
                    .andExpect(status().isInternalServerError())
                    .andExpect(jsonPath("$.status").value(500))
                    .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL));
        }

        @Test
        @DisplayName("uncaught exception returns redacted 500 Problem Details")
        void evaluate_uncaughtException() throws Exception {
            when(rubricExecutionService.evaluate(eq("piqi.core"), isNull(), any(), eq(true), isNull()))
                    .thenThrow(new RuntimeException("boom"));

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/$rubric-validate")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content("{\"payload\": {\"resourceType\": \"Patient\"}}"))
                    .andExpect(status().isInternalServerError())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                    .andExpect(jsonPath("$.status").value(500))
                    .andExpect(jsonPath("$.traceId").isNotEmpty())
                    .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL))
                    .andExpect(jsonPath("$.data").doesNotExist())
                    .andExpect(jsonPath("$.errors").doesNotExist());
        }
    }

    @Nested
    @DisplayName("POST /v2/rubrics/{rubricId}/versions/{semver}/$dry-run")
    class DryRun {

        @Test
        void missingPayloadReturnsProblemDetails() throws Exception {
            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/versions/1.0.0/$dry-run")
                            .contentType(MediaType.APPLICATION_JSON).content("{}"))
                    .andExpect(status().isBadRequest())
                    .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                    .andExpect(jsonPath("$.status").value(400))
                    .andExpect(jsonPath("$.traceId").isNotEmpty());
        }

        @Test
        @DisplayName("valid request -> 200, envelope with message 'Dry-run completed'")
        void dryRun_valid() throws Exception {
            ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                    .requestId(UUID.randomUUID())
                    .rubricId("piqi.core")
                    .rubricVersion("1.0.0")
                    .status(RubricResultStatus.ACCEPTABLE)
                    .build();
            when(rubricExecutionService.evaluate(eq("piqi.core"), eq("1.0.0"), any(), eq(false), isNull()))
                    .thenReturn(envelope);

            mockMvc.perform(post(BASE + "/v2/rubrics/piqi.core/versions/1.0.0/$dry-run")
                            .contentType(MediaType.APPLICATION_JSON)
                            .content("{\"payload\": {\"resourceType\": \"Patient\"}}"))
                    .andExpect(status().isOk())
                    .andExpect(jsonPath("$.message").value("Dry-run completed"))
                    .andExpect(jsonPath("$.data.rubricVersion").value("1.0.0"));
        }
    }
}
