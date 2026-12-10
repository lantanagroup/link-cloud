package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.shared.http.ApiProblems;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import org.springframework.http.HttpStatus;
import org.springframework.web.server.ResponseStatusException;
import com.lantanagroup.link.validation.services.ResultCsvExportService;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.web.servlet.AutoConfigureMockMvc;
import org.springframework.boot.test.autoconfigure.web.servlet.WebMvcTest;
import org.springframework.boot.test.mock.mockito.MockBean;
import org.springframework.test.web.servlet.MockMvc;
import java.io.Writer;
import static org.mockito.Mockito.*;
import static org.mockito.ArgumentMatchers.*;
import static org.springframework.test.web.servlet.request.MockMvcRequestBuilders.get;
import static org.springframework.test.web.servlet.result.MockMvcResultMatchers.*;

@WebMvcTest(ResultCsvController.class)
@AutoConfigureMockMvc(addFilters = false)
class ResultCsvControllerTest {
    @Autowired MockMvc mvc;
    @MockBean ResultCsvExportService service;
    @MockBean ReportRetentionGuard retentionGuard;
    static final String ID = "37a93980-ffc4-431c-84c6-b87ac14762d8";

    @Test
    void returnsCsvAttachment() throws Exception {
        when(service.upperBound("facility", ID)).thenReturn(null);
        doAnswer(call -> { ((Writer) call.getArgument(3)).write("resultId,patientId\r\n"); return null; })
                .when(service).write(eq("facility"), eq(ID), isNull(), any(Writer.class));
        mvc.perform(get("/api/validation/facilities/facility/reports/" + ID + "/results.csv"))
                .andExpect(status().isOk())
                .andExpect(header().string("Content-Disposition", "attachment; filename=\"validation-results-" + ID + ".csv\""))
                .andExpect(header().string("Cache-Control", "no-store"))
                .andExpect(content().contentTypeCompatibleWith("text/csv"))
                .andExpect(content().string("resultId,patientId\r\n"));
    }
    @Test
    void returnsProblemWithoutAttachmentWhenQueryFailsBeforeStreaming() throws Exception {
        when(service.upperBound("facility", ID))
                .thenThrow(new org.springframework.dao.DataAccessResourceFailureException("Database unavailable"));
        mvc.perform(get("/api/validation/facilities/facility/reports/" + ID + "/results.csv")
                        .accept("text/csv"))
                .andExpect(status().isInternalServerError())
                .andExpect(header().doesNotExist("Content-Disposition"))
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.status").value(500))
                .andExpect(jsonPath("$.detail").value(ApiProblems.SERVER_ERROR_DETAIL))
                .andExpect(jsonPath("$.traceId").isNotEmpty());
        verify(service, never()).write(anyString(), anyString(), any(), any());
    }

    // LEGLINK-1216: a refusal has to come before the attachment headers, or it cannot be Problem Details.
    @Test
    void refusesWithTheReasonWhenTheClinicalDataIsUnavailable() throws Exception {
        doThrow(new ResponseStatusException(HttpStatus.CONFLICT, ReportRetentionGuard.SCRUBBED_DETAIL + " " + ReportRetentionGuard.DOWNLOAD_REFUSED))
                .when(retentionGuard).requireClinicalData(ID);
        mvc.perform(get("/api/validation/facilities/facility/reports/" + ID + "/results.csv")
                        .accept("text/csv"))
                .andExpect(status().isConflict())
                .andExpect(header().doesNotExist("Content-Disposition"))
                .andExpect(content().contentTypeCompatibleWith("application/problem+json"))
                .andExpect(jsonPath("$.status").value(409))
                .andExpect(jsonPath("$.detail").value("The report's clinical data has been removed. It can no longer be downloaded."));
        verifyNoInteractions(service);
    }

    @Test
    void refusesWhenTheRetentionStatusCannotBeChecked() throws Exception {
        doThrow(new ResponseStatusException(HttpStatus.SERVICE_UNAVAILABLE, ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL))
                .when(retentionGuard).requireClinicalData(ID);
        mvc.perform(get("/api/validation/facilities/facility/reports/" + ID + "/results.csv")
                        .accept("text/csv"))
                .andExpect(status().isServiceUnavailable())
                .andExpect(header().doesNotExist("Content-Disposition"))
                .andExpect(jsonPath("$.detail").value(ReportRetentionGuard.STATUS_UNAVAILABLE_DETAIL));
        verifyNoInteractions(service);
    }

    @Test
    void checksTheRetentionStatusBeforeServing() throws Exception {
        when(service.upperBound("facility", ID)).thenReturn(null);
        mvc.perform(get("/api/validation/facilities/facility/reports/" + ID + "/results.csv")).andExpect(status().isOk());
        var order = inOrder(retentionGuard, service);
        order.verify(retentionGuard).requireClinicalData(ID);
        order.verify(service).upperBound("facility", ID);
    }

    @Test
    void rejectsInvalidUuidBeforeQuerying() throws Exception {
        mvc.perform(get("/api/validation/facilities/facility/reports/invalid/results.csv")).andExpect(status().isBadRequest());
        verifyNoInteractions(service, retentionGuard);
    }
}
