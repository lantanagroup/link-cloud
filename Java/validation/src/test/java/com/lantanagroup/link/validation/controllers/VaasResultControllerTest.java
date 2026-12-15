package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.models.RubricResultDto;
import com.lantanagroup.link.validation.models.RubricResultSummaryDto;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.services.RubricResultQueryService;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.mockito.InOrder;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.http.MediaType;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;
import org.springframework.http.HttpStatus;
import org.springframework.web.server.ResponseStatusException;

import java.util.Optional;
import java.util.UUID;
import java.util.List;

import static org.mockito.Mockito.when;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.doThrow;
import static org.mockito.Mockito.inOrder;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

@WebMvcTest(VaasResultController.class)
@AutoConfigureMockMvc(addFilters = false)
class VaasResultControllerTest {

    private static final String BASE = "/api/validation/requests";

    @Autowired
    private MockMvc mockMvc;

    @MockBean
    private RubricResultQueryService resultQueryService;

    @MockBean
    private ReportRetentionGuard reportRetentionGuard;

    @Test
    @DisplayName("GET a known request id returns 200 with the mapped result DTO")
    void returnsPersistedResult() throws Exception {
        UUID requestId = UUID.randomUUID();
        RubricResultDto dto = RubricResultDto.builder()
                .requestId(requestId)
                .resultId(1L)
                .rubricId("piqi.core")
                .status(RubricResultStatus.ACCEPTABLE)
                .build();
        when(resultQueryService.findByRequestId(requestId)).thenReturn(Optional.of(dto));

        mockMvc.perform(get(BASE + "/" + requestId))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.rubricId").value("piqi.core"))
                .andExpect(jsonPath("$.status").value("ACCEPTABLE"));
    }

    @Test
    @DisplayName("GET an unknown request id returns 404")
    void returnsNotFoundForUnknownId() throws Exception {
        UUID requestId = UUID.randomUUID();
        when(resultQueryService.findByRequestId(requestId)).thenReturn(Optional.empty());

        mockMvc.perform(get(BASE + "/" + requestId))
                .andExpect(status().isNotFound())
                .andExpect(content().contentTypeCompatibleWith(MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(404))
                .andExpect(jsonPath("$.traceId").isNotEmpty());
    }

    @Test
    void returnsResultsByReport() throws Exception {
        UUID requestId = UUID.randomUUID();

        RubricResultSummaryDto dto = RubricResultSummaryDto.builder()
                .requestId(requestId)
                .resultId(1L)
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .status(RubricResultStatus.ACCEPTABLE)
                .hasExecutionErrors(false)
                .subject(SubjectDto.builder()
                        .facilityId("f1")
                        .reportId("r1")
                        .patientId("p1")
                        .build())
                .build();

        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        when(resultQueryService.findByReport(
                "f1", "r1", null, pageable))
                .thenReturn(new PagedData<>(
                        List.of(dto), 0, 20, 1, 1));

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.content.length()").value(1))
                .andExpect(jsonPath("$.content[0].requestId")
                        .value(requestId.toString()))
                .andExpect(jsonPath("$.content[0].resultId").value(1))
                .andExpect(jsonPath("$.content[0].rubricId").value("piqi.core"))
                .andExpect(jsonPath("$.content[0].rubricVersionId").value(10))
                .andExpect(jsonPath("$.content[0].status").value("ACCEPTABLE"))
                .andExpect(jsonPath("$.content[0].hasExecutionErrors").isBoolean())
                .andExpect(jsonPath("$.content[0].hasExecutionErrors").value(false))
                .andExpect(jsonPath("$.content[0].subject.facilityId").value("f1"))
                .andExpect(jsonPath("$.content[0].subject.reportId").value("r1"))
                .andExpect(jsonPath("$.content[0].subject.patientId").value("p1"))
                .andExpect(jsonPath("$.page").value(0))
                .andExpect(jsonPath("$.size").value(20))
                .andExpect(jsonPath("$.totalElements").value(1))
                .andExpect(jsonPath("$.totalPages").value(1));

        InOrder order = inOrder(reportRetentionGuard, resultQueryService);

        order.verify(reportRetentionGuard).requireClinicalData("r1");

        order.verify(resultQueryService).findByReport(
                "f1", "r1", null, pageable);
    }

    @Test
    @DisplayName("GET report results exposes rubric execution errors independently of validation status")
    void returnsResultsWithExecutionErrors() throws Exception {
        RubricResultSummaryDto ordinaryValidationFailure =
                RubricResultSummaryDto.builder()
                        .requestId(UUID.randomUUID())
                        .resultId(1L)
                        .rubricId("piqi.core")
                        .rubricVersionId(10L)
                        .status(RubricResultStatus.UNACCEPTABLE)
                        .hasExecutionErrors(false)
                        .subject(SubjectDto.builder()
                                .facilityId("f1")
                                .reportId("r1")
                                .patientId("p1")
                                .build())
                        .build();

        RubricResultSummaryDto executionFailure =
                RubricResultSummaryDto.builder()
                        .requestId(UUID.randomUUID())
                        .resultId(2L)
                        .rubricId("piqi.core")
                        .rubricVersionId(10L)
                        .status(RubricResultStatus.UNACCEPTABLE)
                        .hasExecutionErrors(true)
                        .subject(SubjectDto.builder()
                                .facilityId("f1")
                                .reportId("r1")
                                .patientId("p2")
                                .build())
                        .build();

        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        when(resultQueryService.findByReport(
                "f1", "r1", null, pageable))
                .thenReturn(new PagedData<>(
                        List.of(ordinaryValidationFailure, executionFailure),
                        0, 20, 2, 1));

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.content.length()").value(2))
                .andExpect(jsonPath("$.content[0].resultId").value(1))
                .andExpect(jsonPath("$.content[0].subject.patientId").value("p1"))
                .andExpect(jsonPath("$.content[0].status").value("UNACCEPTABLE"))
                .andExpect(jsonPath("$.content[0].hasExecutionErrors").isBoolean())
                .andExpect(jsonPath("$.content[0].hasExecutionErrors").value(false))
                .andExpect(jsonPath("$.content[1].resultId").value(2))
                .andExpect(jsonPath("$.content[1].subject.patientId").value("p2"))
                .andExpect(jsonPath("$.content[1].status").value("UNACCEPTABLE"))
                .andExpect(jsonPath("$.content[1].hasExecutionErrors").isBoolean())
                .andExpect(jsonPath("$.content[1].hasExecutionErrors").value(true))
                .andExpect(jsonPath("$.totalElements").value(2))
                .andExpect(jsonPath("$.totalPages").value(1));

        verify(resultQueryService).findByReport(
                "f1", "r1", null, pageable);
    }

    @Test
    void returnsResultsByReportAndPatient() throws Exception {
        PageRequest pageable = PageRequest.of(
                1, 10, Sort.by("resultId").ascending());

        when(resultQueryService.findByReport(
                "f1", "r1", "p1", pageable))
                .thenReturn(new PagedData<>(
                        List.of(), 1, 10, 0, 0));

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1")
                        .param("patientId", "p1")
                        .param("page", "1")
                        .param("size", "10"))
                .andExpect(status().isOk())
                .andExpect(jsonPath("$.content").isEmpty())
                .andExpect(jsonPath("$.page").value(1))
                .andExpect(jsonPath("$.size").value(10))
                .andExpect(jsonPath("$.totalElements").value(0))
                .andExpect(jsonPath("$.totalPages").value(0));

        verify(resultQueryService).findByReport(
                "f1", "r1", "p1", pageable);
    }

    @Test
    void rejectsMissingFacilityId() throws Exception {
        mockMvc.perform(get(BASE)
                        .param("reportId", "r1"))
                .andExpect(status().isBadRequest());

        verifyNoInteractions(reportRetentionGuard, resultQueryService);
    }

    @Test
    void rejectsMissingReportId() throws Exception {
        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1"))
                .andExpect(status().isBadRequest());

        verifyNoInteractions(reportRetentionGuard, resultQueryService);
    }

    @Test
    void rejectsBlankIdentifiers() throws Exception {
        mockMvc.perform(get(BASE)
                        .param("facilityId", " ")
                        .param("reportId", "r1"))
                .andExpect(status().isBadRequest())
                .andExpect(content().contentTypeCompatibleWith(
                        MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(400))
                .andExpect(jsonPath("$.detail")
                        .value("facilityId must not be blank"))
                .andExpect(jsonPath("$.traceId").isNotEmpty());

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", " "))
                .andExpect(status().isBadRequest())
                .andExpect(content().contentTypeCompatibleWith(
                        MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(400))
                .andExpect(jsonPath("$.detail")
                        .value("reportId must not be blank"))
                .andExpect(jsonPath("$.traceId").isNotEmpty());

        verifyNoInteractions(reportRetentionGuard, resultQueryService);
    }

    @ParameterizedTest
    @CsvSource({
            "page, -1, page must be at least 0",
            "size, 0, size must be between 1 and 100",
            "size, 101, size must be between 1 and 100"
    })
    void rejectsInvalidPagination(
            String parameter, String value, String expectedDetail)
            throws Exception {

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1")
                        .param(parameter, value))
                .andExpect(status().isBadRequest())
                .andExpect(content().contentTypeCompatibleWith(
                        MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(400))
                .andExpect(jsonPath("$.detail").value(expectedDetail))
                .andExpect(jsonPath("$.traceId").isNotEmpty());

        verifyNoInteractions(reportRetentionGuard, resultQueryService);
    }

    @ParameterizedTest
    @CsvSource({
            "The report's clinical data is pending deletion.",
            "The report's clinical data has been removed."
    })
    void rejectsReportsWithUnavailableClinicalData(String reason)
            throws Exception {

        String expectedDetail =
                reason + " " + ReportRetentionGuard.DOWNLOAD_REFUSED;

        doThrow(new ResponseStatusException(
                HttpStatus.CONFLICT, expectedDetail))
                .when(reportRetentionGuard).requireClinicalData("r1");

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1"))
                .andExpect(status().isConflict())
                .andExpect(content().contentTypeCompatibleWith(
                        MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(409))
                .andExpect(jsonPath("$.detail").value(expectedDetail))
                .andExpect(jsonPath("$.traceId").isNotEmpty());

        verify(reportRetentionGuard).requireClinicalData("r1");
        verifyNoInteractions(resultQueryService);
    }

    @Test
    void rejectsRequestWhenRetentionStatusCannotBeChecked()
            throws Exception {

        doThrow(new ResponseStatusException(
                HttpStatus.SERVICE_UNAVAILABLE,
                ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL))
                .when(reportRetentionGuard).requireClinicalData("r1");

        mockMvc.perform(get(BASE)
                        .param("facilityId", "f1")
                        .param("reportId", "r1"))
                .andExpect(status().isServiceUnavailable())
                .andExpect(content().contentTypeCompatibleWith(
                        MediaType.APPLICATION_PROBLEM_JSON))
                .andExpect(jsonPath("$.status").value(503))
                .andExpect(jsonPath("$.detail").value(
                        ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL))
                .andExpect(jsonPath("$.traceId").isNotEmpty());

        verify(reportRetentionGuard).requireClinicalData("r1");
        verifyNoInteractions(resultQueryService);
    }
}
