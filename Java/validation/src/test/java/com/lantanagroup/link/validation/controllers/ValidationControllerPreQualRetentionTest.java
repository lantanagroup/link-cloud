package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.shared.entities.ReportScheduleModel;
import com.lantanagroup.link.shared.services.ReportClient;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import com.lantanagroup.link.validation.services.CategorizationService;
import com.lantanagroup.link.validation.services.PreQualService;
import com.lantanagroup.link.validation.services.RubricExecutionService;
import com.lantanagroup.link.validation.services.ValidationService;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.test.web.servlet.MockMvc;

import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.content;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.jsonPath;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.status;

/**
 * The pre-qualification report is built from saved findings, so it is refused once the report's clinical
 * data is pending deletion or has been removed (LEGLINK-1216).
 */
@WebMvcTest(ValidationController.class)
@AutoConfigureMockMvc(addFilters = false)
class ValidationControllerPreQualRetentionTest {
    private static final String REPORT_ID = "37a93980-ffc4-431c-84c6-b87ac14762d8";

    @Autowired
    private MockMvc mockMvc;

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
        when(reportClient.getReportSchedule(REPORT_ID)).thenReturn(schedule);

        mockMvc.perform(get("/api/validation/pre-qual/facility/" + REPORT_ID))
                .andExpect(status().isConflict())
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.detail").value(expectedReason));

        verifyNoInteractions(resultRepository, preQualService);
    }
}
