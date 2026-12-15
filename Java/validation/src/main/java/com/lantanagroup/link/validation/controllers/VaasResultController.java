
package com.lantanagroup.link.validation.controllers;

import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.validation.models.RubricResultDto;
import com.lantanagroup.link.validation.models.RubricResultSummaryDto;
import com.lantanagroup.link.validation.records.PagedData;
import com.lantanagroup.link.validation.services.RubricResultQueryService;
import io.swagger.v3.oas.annotations.Operation;
import io.swagger.v3.oas.annotations.security.SecurityRequirement;
import io.swagger.v3.oas.annotations.tags.Tag;
import lombok.RequiredArgsConstructor;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;
import org.springframework.http.HttpStatus;
import org.springframework.http.ResponseEntity;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.UUID;

@RestController
@RequestMapping("/api/validation/requests")
@RequiredArgsConstructor
@SecurityRequirement(name = "bearer-key")
@Tag(name = "Rubric Results", description = "Query persisted rubric evaluation results")
public class VaasResultController {

    private static final int MAX_PAGE_SIZE = 100;

    private final RubricResultQueryService resultQueryService;
    private final ReportRetentionGuard reportRetentionGuard;

    @Operation(summary = "Fetch a persisted rubric result by request id")
    @GetMapping("/{requestId}")
    public ResponseEntity<RubricResultDto> getByRequestId(
            @PathVariable UUID requestId) {
        return resultQueryService.findByRequestId(requestId)
                .map(ResponseEntity::ok)
                .orElseThrow(() -> new ResponseStatusException(HttpStatus.NOT_FOUND, "Rubric result not found"));
    }

    @Operation(summary = "Fetch persisted rubric results for a facility and report")
    @PreAuthorize("hasAuthority('IsLinkAdmin')")
    @GetMapping
    public ResponseEntity<PagedData<RubricResultSummaryDto>> getByReport(
            @RequestParam String facilityId,
            @RequestParam String reportId,
            @RequestParam(required = false) String patientId,
            @RequestParam(defaultValue = "0") int page,
            @RequestParam(defaultValue = "20") int size) {

        if (facilityId.isBlank()) {
            throw new ResponseStatusException(
                    HttpStatus.BAD_REQUEST, "facilityId must not be blank");
        }

        if (reportId.isBlank()) {
            throw new ResponseStatusException(
                    HttpStatus.BAD_REQUEST, "reportId must not be blank");
        }

        if (page < 0) {
            throw new ResponseStatusException(
                    HttpStatus.BAD_REQUEST, "page must be at least 0");
        }

        if (size < 1 || size > MAX_PAGE_SIZE) {
            throw new ResponseStatusException(
                    HttpStatus.BAD_REQUEST,
                    "size must be between 1 and " + MAX_PAGE_SIZE);
        }

        reportRetentionGuard.requireClinicalData(reportId);

        PageRequest pageable = PageRequest.of(
                page, size, Sort.by("resultId").ascending());

        return ResponseEntity.ok(
                resultQueryService.findByReport(
                        facilityId, reportId, patientId, pageable));
    }
}
