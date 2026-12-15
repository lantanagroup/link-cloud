package com.lantanagroup.link.measureeval.controllers;

import com.lantanagroup.link.measureeval.repositories.PatientReportingEvaluationStatusRepository;
import com.lantanagroup.link.measureeval.services.PatientStatusBundler;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.http.HttpStatus;
import org.springframework.test.web.servlet.MockMvc;
import org.springframework.test.web.servlet.setup.MockMvcBuilders;
import org.springframework.web.server.ResponseStatusException;

import java.util.Optional;

import static org.mockito.Mockito.*;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.*;

/**
 * The per-patient evaluation input stops being served once the report is pending deletion or scrubbed
 * (LEGLINK-1216).
 */
class PatientControllerRetentionTest {
    private static final String URL = "/api/measureeval/patient/facility/report-1/patient-1";

    private final PatientReportingEvaluationStatusRepository repository = mock(PatientReportingEvaluationStatusRepository.class);
    private final PatientStatusBundler bundler = mock(PatientStatusBundler.class);
    private final ReportRetentionGuard retentionGuard = mock(ReportRetentionGuard.class);
    private MockMvc mvc;

    @BeforeEach
    void setUp() {
        mvc = MockMvcBuilders.standaloneSetup(new PatientController(repository, bundler, retentionGuard))
                .setControllerAdvice(new ExceptionHandlers())
                .build();
    }

    // After a scrub the patient's rows are gone, so the reason has to come before the lookup that would
    // only say "not found".
    @Test
    void refusesWithTheReasonBeforeLookingThePatientUp() throws Exception {
        doThrow(new ResponseStatusException(HttpStatus.CONFLICT,
                ReportRetentionGuard.SCRUBBED_DETAIL + " " + ReportRetentionGuard.DOWNLOAD_REFUSED))
                .when(retentionGuard).requireClinicalData("report-1");

        mvc.perform(get(URL))
                .andExpect(status().isConflict())
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.status").value(409))
                .andExpect(jsonPath("$.detail").value("The report's clinical data has been removed. It can no longer be downloaded."));

        verifyNoInteractions(repository, bundler);
    }

    @Test
    void refusesWhenTheRetentionStatusCannotBeChecked() throws Exception {
        doThrow(new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL))
                .when(retentionGuard).requireClinicalData("report-1");

        mvc.perform(get(URL))
                .andExpect(status().isServiceUnavailable())
                .andExpect(jsonPath("$.detail").value(ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL));

        verifyNoInteractions(repository, bundler);
    }

    @Test
    void aReportThatHasNeverBeenInACleanupIsLookedUpAsBefore() throws Exception {
        when(repository.findByFacilityIdAndPatientIdAndReportsReportTrackingId("facility", "patient-1", "report-1"))
                .thenReturn(Optional.empty());

        mvc.perform(get(URL)).andExpect(status().isNotFound());

        verify(retentionGuard).requireClinicalData("report-1");
        verify(repository).findByFacilityIdAndPatientIdAndReportsReportTrackingId("facility", "patient-1", "report-1");
    }
}
