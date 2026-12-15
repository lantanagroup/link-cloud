package com.lantanagroup.link.measureeval.controllers;

import io.swagger.v3.oas.annotations.Operation;
import io.swagger.v3.oas.annotations.responses.ApiResponse;
import com.lantanagroup.link.measureeval.repositories.PatientReportingEvaluationStatusRepository;
import com.lantanagroup.link.measureeval.services.PatientStatusBundler;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import org.hl7.fhir.r4.model.Bundle;
import org.springframework.http.HttpStatus;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RestController;
import org.springframework.web.server.ResponseStatusException;

@RestController
@RequestMapping("/api/measureeval/patient")
@PreAuthorize("hasAnyRole('LinkUser', 'LinkAdministrator')")
public class PatientController {
    private final PatientReportingEvaluationStatusRepository patientReportingEvaluationStatusRepository;
    private final PatientStatusBundler patientStatusBundler;
    private final ReportRetentionGuard reportRetentionGuard;

    public PatientController(PatientReportingEvaluationStatusRepository patientReportingEvaluationStatusRepository, PatientStatusBundler patientStatusBundler, ReportRetentionGuard reportRetentionGuard) {
        this.patientReportingEvaluationStatusRepository = patientReportingEvaluationStatusRepository;
        this.patientStatusBundler = patientStatusBundler;
        this.reportRetentionGuard = reportRetentionGuard;
    }

    /**
     * Returns one patient's stored evaluation input for a report.
     *
     * <p>Refused with 409 once the report is pending deletion or scrubbed, and with 503 when Report cannot
     * say which. The check comes first: after a scrub the rows below are gone, and "not found" would not
     * tell the caller why.
     */
    @Operation(summary = "Download one patient's stored evaluation input for a report")
    @ApiResponse(responseCode = "200", description = "The patient's evaluation input as a FHIR Bundle")
    @ApiResponse(responseCode = "404", description = "No stored evaluation input for that patient and report")
    @ApiResponse(responseCode = "409", description = "The report's clinical data is pending deletion or has been removed; Problem Details")
    @ApiResponse(responseCode = "503", description = "The report's retention status could not be checked; Problem Details")
    @GetMapping("/{facilityId}/{reportId}/{patientId}")
    public Bundle getPatientData(@PathVariable String facilityId, @PathVariable String reportId, @PathVariable String patientId) {
        reportRetentionGuard.requireClinicalData(reportId);

        var patientReportStatus = patientReportingEvaluationStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(facilityId, patientId, reportId).orElse(null);

        if (patientReportStatus == null) {
            throw new ResponseStatusException(HttpStatus.NOT_FOUND, "facilityId, reportId, or patientId not found");
        }

        return patientStatusBundler.createBundle(facilityId, patientReportStatus.getCorrelationId());
    }
}
