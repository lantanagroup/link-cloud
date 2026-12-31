package com.lantanagroup.link.validation.controllers;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.shared.entities.ReportScheduleModel;
import com.lantanagroup.link.shared.http.ApiProblems;
import com.lantanagroup.link.shared.services.ReportRetentionGuard;
import com.lantanagroup.link.shared.utils.IssueSeverityUtils;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.entities.*;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import com.lantanagroup.link.validation.models.EvaluateRequestDto;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.records.ApiResponse;
import com.lantanagroup.link.validation.services.CategorizationService;
import com.lantanagroup.link.validation.services.PreQualService;
import com.lantanagroup.link.validation.services.RubricExecutionService;
import com.lantanagroup.link.validation.services.ValidationService;
import io.swagger.v3.oas.annotations.Operation;
import io.swagger.v3.oas.annotations.security.SecurityRequirement;
import jakarta.validation.Valid;
import org.apache.commons.lang3.StringUtils;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.http.HttpStatus;
import org.springframework.http.MediaType;
import org.springframework.http.ResponseEntity;
import org.springframework.security.access.prepost.PreAuthorize;
import org.springframework.web.bind.WebDataBinder;
import org.springframework.web.bind.annotation.*;
import org.springframework.web.server.ResponseStatusException;

import java.util.List;
import java.util.Map;
import java.util.function.Function;
import java.util.stream.Collectors;
import java.util.stream.Stream;

@RestController
@RequestMapping("/api/validation")
@SecurityRequirement(name = "bearer-key")
public class ValidationController {
    private static final Logger logger = LoggerFactory.getLogger(ValidationController.class);
    private final FhirContext fhirContext;
    private final ValidationService validationService;
    private final CategorizationService categorizationService;
    private final ResultRepository resultRepository;

    private final PreQualService preQualService;
    private final ReportRetentionGuard retentionGuard;
    private final RubricExecutionService rubricExecutionService;

    private final Logger _logger = LoggerFactory.getLogger(ValidationController.class);

    final String[] DISALLOWED_FIELDS = new String[]{};
    @InitBinder
    public void initBinder(WebDataBinder binder) {
        binder.setDisallowedFields(DISALLOWED_FIELDS);
    }

    public ValidationController(
            ReportRetentionGuard retentionGuard,
            FhirContext fhirContext,
            ValidationService validationService,
            CategorizationService categorizationService,
            ResultRepository resultRepository,
            PreQualService preQualService,
            RubricExecutionService rubricExecutionService) {
        this.retentionGuard = retentionGuard;
        this.fhirContext = fhirContext;
        this.validationService = validationService;
        this.categorizationService = categorizationService;
        this.resultRepository = resultRepository;
        this.preQualService = preQualService;
        this.rubricExecutionService = rubricExecutionService;
    }

    private List<ResultSummary> summarize(List<Result> results, Function<Result, Stream<String>> mapper) {
        return results.stream()
                .flatMap(mapper)
                .collect(Collectors.groupingBy(Function.identity(), Collectors.counting()))
                .entrySet().stream()
                .sorted(Map.Entry.<String, Long>comparingByValue().reversed())
                .map(ResultSummary::new)
                .toList();
    }

    private static void markUncategorized(List<Result> results) {
        for (Result result : results) {
            if (result.getCategories().isEmpty()) {
                result.setCategories(List.of(Category.UNCATEGORIZED));
            }
        }
    }

    private List<?> getCategorizeResponse(boolean summarize, List<Result> results) {
        markUncategorized(results);
        return summarize
                ? summarize(results, result -> result.getCategories().stream().map(Category::getTitle))
                : results;
    }

    @Operation(summary = "Validates a FHIR resource")
    @PostMapping("/$validate")
    public List<?> validate(
            @RequestParam(defaultValue = "false") boolean categorize,
            @RequestParam(defaultValue = "false") boolean summarize,
            @RequestBody String json) {
        if (StringUtils.isBlank(json)) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "No resource provided");
        }
        IBaseResource resource;
        try {
            resource = fhirContext.newJsonParser().parseResource(json);
        } catch (Exception e) {
            throw new ResponseStatusException(
                    HttpStatus.BAD_REQUEST,
                    String.format("Failed to parse resource: %s", e.getMessage()), e);
        }

        List<Result> results = validationService.validate(resource);

        if (categorize) {
            categorizationService.categorize(results);

            return getCategorizeResponse(summarize, results);
        } else {
            return summarize ? summarize(results, result -> Stream.of(result.getMessage())) : results;
        }
    }

    @Operation(summary = "Categorizes validation results using latest rules")
    @PostMapping(path = "/$categorize", consumes = MediaType.APPLICATION_JSON_VALUE)
    public List<?> categorize(
            @RequestParam(defaultValue = "false") boolean summarize,
            @RequestBody List<Result> results) {
        categorizationService.categorizeSingleQuery(results);
        return getCategorizeResponse(summarize, results);
    }

    @Operation(summary = "Categorizes validation results using specified rules")
    @PostMapping(path = "/$categorize", consumes = MediaType.MULTIPART_FORM_DATA_VALUE)
    public List<?> categorize(
            @RequestParam(defaultValue = "false") boolean summarize,
            @RequestPart List<Result> results,
            @RequestPart(name = "categories") List<CategorySnapshot> categorySnapshots) {
        categorizationService.categorize(results, categorySnapshots);
        return getCategorizeResponse(summarize, results);
    }

    @Operation(summary = "Download a pre-qual validation report")
    // Spelled out in full: this controller already imports the service's own ApiResponse record.
    @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "409",
            description = "The report's clinical data is pending deletion or has been removed; Problem Details")
    @io.swagger.v3.oas.annotations.responses.ApiResponse(responseCode = "503",
            description = "The report's retention status could not be checked; Problem Details")
    @GetMapping(path = "/pre-qual/{facilityId}/{reportId}",  produces = {"text/html"})
    public ResponseEntity<?> getPreQualValidationReport(
            @PathVariable String facilityId,
            @PathVariable String reportId,
            @RequestParam(name = "severity", defaultValue = "INFORMATION") OperationOutcome.IssueSeverity severity)
    {
        if (StringUtils.isBlank(facilityId)) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Facility ID is required");
        }

        if (StringUtils.isBlank(reportId)) {
            throw new ResponseStatusException(HttpStatus.BAD_REQUEST, "Report ID is required");
        }

        ReportScheduleModel reportSummary = getReportSummary(reportId);

        //get the results for the specified facility and report
        var results = resultRepository.findAllByFacilityIdAndReportId(facilityId, reportId).stream()
                .filter(result -> IssueSeverityUtils.isAsSevere(result.getSeverity(), severity))
                .toList();

        if (results.isEmpty()) {
            throw new ResponseStatusException(HttpStatus.NOT_FOUND,
                    "No results found for the specified facility and report id");
        }

        // categorize the results
        categorizationService.categorize(results);

        // mark uncategorized results
        markUncategorized(results);

        // create pre-qual summary
        PreQualSummary summary = new PreQualSummary(reportSummary);
        summary.setResults(results);
        summary.setCategories(results.stream()
                .flatMap(result -> result.getCategories().stream())
                .distinct()
                .toList());

        try {
            String preQualReport = preQualService.generateSimplePreQualReport(summary);

            return ResponseEntity.ok()
                    .contentType(MediaType.TEXT_HTML)
                    .body(preQualReport);
        } catch (Exception e) {

            _logger.error(
                    "Failed to generate pre-qual validation report for facility {} and report {}",
                    LogUtils.sanitize(facilityId),
                    LogUtils.sanitize(reportId),
                    e);
            return ApiProblems.response(HttpStatus.INTERNAL_SERVER_ERROR, null, null);

        }
    }

    // The report is built from saved findings, which a retention cleanup deletes, so the schedule comes
    // through the guard: 409 once the clinical data is going or gone, 503 when Report cannot be asked. A
    // soft-deleted report is looked up too, since it can be in a cleanup like any other.
    private ReportScheduleModel getReportSummary(String reportId) {
        try {
            return retentionGuard.getScheduleWithClinicalData(reportId);
        } catch (ResponseStatusException ex) {
            throw ex;
        } catch (Exception ex) {
            _logger.error("Unexpected error while retrieving report schedule summary model from report service: {}",
                    LogUtils.sanitize(ex.getMessage()), ex);
            throw ex;
        }
    }

    @Operation(summary = "Perform rubric validation synchronously against a FHIR payload (v2)")
    @PostMapping("/v2/rubrics/{rubricId}/$rubric-validate")
    public ResponseEntity<ApiResponse<ValidationResultEnvelope>> evaluate(
            @PathVariable String rubricId,
            @RequestParam(name = "version", required = false) String version,
            @RequestHeader(name = "X-Correlation-Id", required = false) String correlationId,
            @Valid @RequestBody EvaluateRequestDto request) {
        ValidationResultEnvelope result = rubricExecutionService.evaluate(
                rubricId, version, request, true, correlationId);
        return ResponseEntity.ok(ApiResponse.ok("Rubric validation completed", result));
    }

    // Part of managing a rubric: it runs a version that may still be a draft, and its outcome is recorded on
    // the version, where publishing can depend on it. For Link administrators, as the registry is.
    @Operation(summary = "Dry-run a rubric: no result is persisted, but the outcome is recorded on the version (v2)")
    @PreAuthorize("hasAuthority('IsLinkAdmin')")
    @PostMapping("/v2/rubrics/{rubricId}/versions/{semver}/$dry-run")
    public ResponseEntity<ApiResponse<ValidationResultEnvelope>> dryRun(
            @PathVariable String rubricId,
            @PathVariable String semver,
            @RequestHeader(name = "X-Correlation-Id", required = false) String correlationId,
            @Valid @RequestBody EvaluateRequestDto request) {
        ValidationResultEnvelope result = rubricExecutionService.evaluate(
                rubricId, semver, request, false, correlationId);
        return ResponseEntity.ok(ApiResponse.ok("Dry-run completed", result));
    }
}
