package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RubricResultDto;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.SummaryDto;
import com.lantanagroup.link.validation.models.TraceDto;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricFindingRepository;
import com.lantanagroup.link.validation.repositories.RubricResultRepository;
import com.lantanagroup.link.validation.models.RubricResultSummaryDto;
import com.lantanagroup.link.validation.records.PagedData;
import org.springframework.data.domain.Page;
import org.springframework.data.domain.Pageable;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;
import java.util.stream.Collectors;
import java.util.HashSet;
import java.util.Set;


@Service
@RequiredArgsConstructor
@Slf4j
public class RubricResultQueryService {

    private static final Set<String> EXECUTION_ERROR_CODES = Set.of(
            "check-execution-error",
            "custom-check-not-found",
            "custom-check-error",
            "fhirpath-evaluation-error");

    private final RubricResultRepository rubricResultRepository;
    private final RubricFindingRepository rubricFindingRepository;
    private final RubricCheckRepository rubricCheckRepository;
    private final ObjectMapper objectMapper;
    private final ValidationPolicyConfig policyConfig;

    @Transactional(readOnly = true)
    public Optional<RubricResultDto> findByRequestId(UUID requestId) {
        return rubricResultRepository.findByRequestId(requestId).map(this::toDto);
    }

    @Transactional(readOnly = true)
    public PagedData<RubricResultSummaryDto> findByReport(
            String facilityId,
            String reportId,
            String patientId,
            Pageable pageable) {

        Page<RubricResult> results;

        if (patientId == null || patientId.isBlank()) {
            results = rubricResultRepository.findByFacilityIdAndReportId(
                    facilityId, reportId, pageable);
        } else {
            results = rubricResultRepository.findByFacilityIdAndReportIdAndPatientId(
                    facilityId, reportId, patientId, pageable);
        }

        if (results.isEmpty()) {
            return PagedData.from(
                    results, result -> toSummaryDto(result, false));
        }

        List<Long> resultIds = results.getContent().stream()
                .map(RubricResult::getResultId)
                .toList();

        Set<Long> executionErrorResultIds = new HashSet<>(
                rubricFindingRepository.findResultIdsByCodes(
                        resultIds, EXECUTION_ERROR_CODES));

        return PagedData.from(
                results,
                result -> toSummaryDto(
                        result,
                        executionErrorResultIds.contains(result.getResultId())));
    }

    private RubricResultSummaryDto toSummaryDto(
            RubricResult r,
            boolean hasExecutionErrors) {

        return RubricResultSummaryDto.builder()
                .requestId(r.getRequestId())
                .resultId(r.getResultId())
                .rubricId(r.getRubricId())
                .rubricVersionId(r.getRubricVersionId())
                .correlationId(r.getCorrelationId())
                .subject(subject(r))
                .status(r.getStatus())
                .summary(SummaryDto.builder()
                        .errorCount(r.getErrorCount())
                        .warningCount(r.getWarningCount())
                        .informationCount(r.getInformationCount())
                        .build())
                .trace(TraceDto.builder()
                        .requestedAt(r.getRequestedAt())
                        .completedAt(r.getCompletedAt())
                        .durationMs(r.getDurationMs())
                        .build())
                .hasExecutionErrors(hasExecutionErrors)
                .build();
    }

    private RubricResultDto toDto(RubricResult r) {
        List<RubricFinding> findings = rubricFindingRepository.findByResultId(r.getResultId());
        Map<Long, String> localIdByCheckId = resolveCheckLocalIds(findings);
        // The same flag that governs these fields on a fresh evaluation's response.
        boolean includeOriginalSeverity = policyConfig.getResponse().isIncludeOriginalSeverity();

        List<FindingDto> findingDtos = findings.stream()
                .map(f -> FindingDto.builder()
                        .id(f.getFindingId())
                        .checkId(localIdByCheckId.getOrDefault(f.getCheckId(),
                                f.getCheckId() != null ? f.getCheckId().toString() : null))
                        .dimension(f.getDimension())
                        .severity(f.getSeverity())
                        .originalSeverity(includeOriginalSeverity ? f.getOriginalSeverity() : null)
                        .overriddenSeverity(includeOriginalSeverity && f.getOriginalSeverity() != null
                                && f.getOriginalSeverity() != f.getSeverity() ? f.getSeverity() : null)
                        .code(f.getCode())
                        .message(f.getMessage())
                        .location(f.getLocation())
                        .expression(f.getExpression())
                        .build())
                .collect(Collectors.toList());

        return RubricResultDto.builder()
                .requestId(r.getRequestId())
                .resultId(r.getResultId())
                .rubricId(r.getRubricId())
                .rubricVersionId(r.getRubricVersionId())
                .correlationId(r.getCorrelationId())
                .requestor(r.getRequestor())
                .subject(subject(r))
                .payloadRef(r.getPayloadRef())
                .status(r.getStatus())
                .score(parseScore(r))
                .summary(SummaryDto.builder()
                        .errorCount(r.getErrorCount())
                        .warningCount(r.getWarningCount())
                        .informationCount(r.getInformationCount())
                        .build())
                .findings(findingDtos)
                .trace(TraceDto.builder()
                        .requestedAt(r.getRequestedAt())
                        .completedAt(r.getCompletedAt())
                        .durationMs(r.getDurationMs())
                        .build())
                .build();
    }

    private Map<Long, String> resolveCheckLocalIds(List<RubricFinding> findings) {
        List<Long> checkIds = findings.stream()
                .map(RubricFinding::getCheckId)
                .filter(java.util.Objects::nonNull)
                .distinct()
                .collect(Collectors.toList());
        if (checkIds.isEmpty()) {
            return Map.of();
        }
        return rubricCheckRepository.findAllById(checkIds).stream()
                .collect(Collectors.toMap(RubricCheck::getCheckId, RubricCheck::getCheckLocalId,
                        (a, b) -> a));
    }

    private SubjectDto subject(RubricResult r) {
        // reconstructed from the flat columns; null when nothing was captured, so we don't emit an empty {}
        if (r.getFacilityId() == null && r.getPatientId() == null && r.getReportId() == null
                && r.getWorkflowTag() == null && r.getStage() == null) {
            return null;
        }
        return SubjectDto.builder()
                .facilityId(r.getFacilityId())
                .patientId(r.getPatientId())
                .reportId(r.getReportId())
                .workflow(r.getWorkflowTag())
                .stage(r.getStage())
                .build();
    }

    private ScoreCardDto parseScore(RubricResult r) {
        if (r.getScoreJson() == null || r.getScoreJson().isBlank()) {
            return null;
        }
        try {
            return objectMapper.readValue(r.getScoreJson(), ScoreCardDto.class);
        } catch (Exception e) {
            log.warn("Failed to parse score_json for result {}: {}", r.getResultId(), e.getMessage());
            return null;
        }
    }
}
