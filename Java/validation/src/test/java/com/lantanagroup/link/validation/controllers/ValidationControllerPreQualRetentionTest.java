package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.shared.entities.ReportScheduleModel;
import com.lantanagroup.link.shared.services.ReportClient;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import com.lantanagroup.link.validation.services.CategorizationService;
import com.lantanagroup.link.validation.services.PreQualService;
import com.lantanagroup.link.validation.services.RubricExecutionService;
import com.lantanagroup.link.validation.services.ValidationService;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.context.annotation.Bean;
import org.springframework.http.HttpStatus;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.web.client.HttpClientErrorException;
import org.springframework.web.client.ResourceAccessException;

import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * The pre-qualification report is built from saved findings, so it is refused once the report's clinical
 * data is pending deletion or has been removed (LEGLINK-1216). The real guard runs here over a mocked Report,
 * so these are the answers a caller of the endpoint gets.
 */
@WebMvcTest(ValidationController.class)
@AutoConfigureMockMvc(addFilters = false)
class ValidationControllerPreQualRetentionTest {
    private static final String REPORT_ID = "37a93980-ffc4-431c-84c6-b87ac14762d8";

    @Autowired
    private MockMvc mockMvc;

    @TestConfiguration
    static class RealGuard {
        @Bean
        ReportRetentionGuard reportRetentionGuard(ReportClient reportClient) {
            return new ReportRetentionGuard(reportClient);
        }
    }

    @MockBean
    private ReportClient reportClient;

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

    @ParameterizedTest
    @CsvSource({
            "Scrubbed,The report's clinical data has been removed. It can no longer be downloaded.",
            "PendingDeletion,The report's clinical data is pending deletion. It can no longer be downloaded."})
    void refusesWithTheReason(String retentionStatus, String expectedReason) throws Exception {
        var schedule = new ReportScheduleModel();
        schedule.setId(REPORT_ID);
        schedule.setRetentionStatus(retentionStatus);
        // Asked for with soft-deleted reports included: one of those can be in a cleanup too.
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenReturn(schedule);

        mockMvc.perform(get("/api/validation/pre-qual/facility/" + REPORT_ID))
                .andExpect(status().isConflict())
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.detail").value(expectedReason));

        verify(reportClient).getReportSchedule(REPORT_ID, true);
        verifyNoInteractions(resultRepository, preQualService);
    }

    // This used to be a bare 500. Clinical data is not served on a guess, and the caller is told why.
    @Test
    void answers503WhenReportCannotBeAsked() throws Exception {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(new ResourceAccessException("Connection refused"));

        mockMvc.perform(get("/api/validation/pre-qual/facility/" + REPORT_ID))
                .andExpect(status().isServiceUnavailable())
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.detail").value(ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL));

        verifyNoInteractions(resultRepository, preQualService);
    }

    // The report cannot be built without its schedule, so a report Report does not have fails as it always has.
    @Test
    void doesNotBuildTheReportWhenReportDoesNotHaveIt() throws Exception {
        when(reportClient.getReportSchedule(REPORT_ID, true)).thenThrow(
                HttpClientErrorException.create(HttpStatus.NOT_FOUND, "", null, null, null));

        mockMvc.perform(get("/api/validation/pre-qual/facility/" + REPORT_ID))
                .andExpect(status().isInternalServerError());

        verifyNoInteractions(resultRepository, preQualService);
    }
}
