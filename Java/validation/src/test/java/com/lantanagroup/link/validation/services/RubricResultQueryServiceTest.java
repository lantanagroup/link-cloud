package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.RubricResultDto;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricFindingRepository;
import com.lantanagroup.link.validation.repositories.RubricResultRepository;
import com.lantanagroup.link.validation.models.RubricResultSummaryDto;
import com.lantanagroup.link.validation.records.PagedData;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import org.springframework.data.domain.Page;
import org.springframework.data.domain.PageImpl;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;

import java.math.BigDecimal;
import java.time.OffsetDateTime;
import java.util.EnumMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.UUID;


import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.verifyNoMoreInteractions;

class RubricResultQueryServiceTest {

    private static final Set<String> EXPECTED_EXECUTION_ERROR_CODES = Set.of(
            "check-execution-error",
            "custom-check-not-found",
            "custom-check-error",
            "fhirpath-evaluation-error");

    private final RubricResultRepository resultRepository = mock(RubricResultRepository.class);
    private final RubricFindingRepository findingRepository = mock(RubricFindingRepository.class);
    private final RubricCheckRepository checkRepository = mock(RubricCheckRepository.class);
    private final ObjectMapper objectMapper = new ObjectMapper();

    private final ValidationPolicyConfig policyConfig = new ValidationPolicyConfig();

    private final RubricResultQueryService service =
            new RubricResultQueryService(resultRepository, findingRepository, checkRepository, objectMapper, policyConfig);

    private RubricFinding storedFinding(long findingId, Long resultId, Severity severity, Severity originalSeverity) {
        return RubricFinding.builder()
                .findingId(findingId)
                .resultId(resultId)
                .checkId(100L)
                .dimension(PiqiDimension.TERMINOLOGY)
                .severity(severity)
                .originalSeverity(originalSeverity)
                .code("valueset-membership-failed")
                .message("not in value set")
                .location("Observation/o" + findingId)
                .expression("Observation.code")
                .build();
    }

    private UUID storedResultWith(Long resultId, RubricFinding... findings) {
        UUID requestId = UUID.randomUUID();
        RubricResult result = RubricResult.builder()
                .resultId(resultId)
                .requestId(requestId)
                .rubricId("piqi.core")
                .status(RubricResultStatus.UNACCEPTABLE)
                .requestedAt(OffsetDateTime.now())
                .completedAt(OffsetDateTime.now())
                .durationMs(1L)
                .build();
        when(resultRepository.findByRequestId(requestId)).thenReturn(Optional.of(result));
        when(findingRepository.findByResultId(eq(resultId))).thenReturn(List.of(findings));
        return requestId;
    }

    @Test
    @DisplayName("a stored finding returns both severities, and the override when a category moved it")
    void returnsBothSeverities() {
        UUID requestId = storedResultWith(3L,
                storedFinding(1L, 3L, Severity.ERROR, Severity.WARNING),
                storedFinding(2L, 3L, Severity.ERROR, Severity.ERROR),
                storedFinding(3L, 3L, Severity.ERROR, null));

        List<FindingDto> findings = service.findByRequestId(requestId).orElseThrow().getFindings();

        assertThat(findings).extracting(FindingDto::getOriginalSeverity)
                .containsExactly(Severity.WARNING, Severity.ERROR, null);
        assertThat(findings).extracting(FindingDto::getOverriddenSeverity)
                .containsExactly(Severity.ERROR, null, null);
    }

    @Test
    @DisplayName("with original severities turned off in the response, a stored finding returns only its severity")
    void originalSeverityCanBeTurnedOff() {
        policyConfig.getResponse().setIncludeOriginalSeverity(false);
        UUID requestId = storedResultWith(4L, storedFinding(1L, 4L, Severity.ERROR, Severity.WARNING));

        FindingDto finding = service.findByRequestId(requestId).orElseThrow().getFindings().get(0);

        assertThat(finding.getSeverity()).isEqualTo(Severity.ERROR);
        assertThat(finding.getOriginalSeverity()).isNull();
        assertThat(finding.getOverriddenSeverity()).isNull();
    }

    @Test
    @DisplayName("unknown request id -> empty Optional (controller turns this into a 404)")
    void unknownRequestIdIsEmpty() {
        UUID requestId = UUID.randomUUID();
        when(resultRepository.findByRequestId(requestId)).thenReturn(Optional.empty());

        assertThat(service.findByRequestId(requestId)).isEmpty();
    }

    @Test
    @DisplayName("maps entity -> DTO: parses score_json, rebuilds subject/summary/trace, resolves check local ids")
    void mapsResultToDto() throws Exception {
        UUID requestId = UUID.randomUUID();
        Long resultId = 1L;
        Long checkId = 100L;

        Map<PiqiDimension, RubricResultStatus> byDim = new EnumMap<>(PiqiDimension.class);
        byDim.put(PiqiDimension.CONFORMANCE, RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        ScoreCardDto score = ScoreCardDto.builder()
                .interpretation(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)
                .byDimension(byDim)
                .valueInPercentage(new BigDecimal("0.75"))
                .build();

        RubricResult result = RubricResult.builder()
                .resultId(resultId)
                .requestId(requestId)
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .status(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)
                .scoreJson(objectMapper.writeValueAsString(score))
                .errorCount(0)
                .warningCount(1)
                .informationCount(0)
                .correlationId("corr-1")
                .requestor("tester")
                .facilityId("f1")
                .patientId("p1")
                .requestedAt(OffsetDateTime.now().minusSeconds(1))
                .completedAt(OffsetDateTime.now())
                .durationMs(42L)
                .build();

        RubricFinding finding = RubricFinding.builder()
                .findingId(1L)
                .resultId(resultId)
                .checkId(checkId)
                .dimension(PiqiDimension.CONFORMANCE)
                .severity(Severity.WARNING)
                .code("terminology-code-invalid")
                .message("bad code")
                .location("Observation/o1")
                .expression("sys|code")
                .build();

        RubricCheck check = RubricCheck.builder()
                .checkId(checkId)
                .checkLocalId("chk-term-1")
                .build();

        when(resultRepository.findByRequestId(requestId)).thenReturn(Optional.of(result));
        when(findingRepository.findByResultId(resultId)).thenReturn(List.of(finding));
        when(checkRepository.findAllById(any())).thenReturn(List.of(check));

        RubricResultDto dto = service.findByRequestId(requestId).orElseThrow();

        assertThat(dto.getRubricId()).isEqualTo("piqi.core");
        assertThat(dto.getRequestId()).isEqualTo(requestId);
        assertThat(dto.getStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        // score_json parsed back into a nested object, not an escaped string
        assertThat(dto.getScore()).isNotNull();
        assertThat(dto.getScore().getValueInPercentage()).isEqualByComparingTo("0.75");
        assertThat(dto.getScore().getByDimension())
                .containsEntry(PiqiDimension.CONFORMANCE, RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        // summary from the flat counts
        assertThat(dto.getSummary().getWarningCount()).isEqualTo(1);
        // subject rebuilt from the flat columns
        assertThat(dto.getSubject().getFacilityId()).isEqualTo("f1");
        assertThat(dto.getSubject().getPatientId()).isEqualTo("p1");
        // trace timing
        assertThat(dto.getTrace().getDurationMs()).isEqualTo(42L);
        // finding's stored check_id UUID resolved to the human-facing local id (matches $rubric-validate)
        assertThat(dto.getFindings()).hasSize(1);
        assertThat(dto.getFindings().get(0).getCheckId()).isEqualTo("chk-term-1");
        assertThat(dto.getFindings().get(0).getCode()).isEqualTo("terminology-code-invalid");
    }

    @Test
    @DisplayName("a null subject (no facility/patient/etc.) is omitted rather than emitted as an empty object")
    void nullSubjectOmitted() {
        UUID requestId = UUID.randomUUID();
        Long resultId = 2L;
        RubricResult result = RubricResult.builder()
                .resultId(resultId)
                .requestId(requestId)
                .rubricId("piqi.core")
                .status(RubricResultStatus.ACCEPTABLE)
                .requestedAt(OffsetDateTime.now())
                .completedAt(OffsetDateTime.now())
                .durationMs(1L)
                .build();
        when(resultRepository.findByRequestId(requestId)).thenReturn(Optional.of(result));
        when(findingRepository.findByResultId(eq(resultId))).thenReturn(List.of());

        RubricResultDto dto = service.findByRequestId(requestId).orElseThrow();

        assertThat(dto.getSubject()).isNull();
        assertThat(dto.getScore()).isNull();
        assertThat(dto.getFindings()).isEmpty();
    }

    @Test
    @DisplayName("returns paginated rubric result summaries for a facility and report")
    void returnsResultsByReport() {
        UUID requestId = UUID.randomUUID();
        OffsetDateTime completedAt = OffsetDateTime.now();

        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        RubricResult result = RubricResult.builder()
                .resultId(1L)
                .requestId(requestId)
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .facilityId("f1")
                .reportId("r1")
                .patientId("p1")
                .status(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)
                .errorCount(0)
                .warningCount(2)
                .informationCount(1)
                .requestedAt(completedAt.minusSeconds(1))
                .completedAt(completedAt)
                .durationMs(1000L)
                .build();

        when(resultRepository.findByFacilityIdAndReportId(
                "f1", "r1", pageable))
                .thenReturn(new PageImpl<>(List.of(result), pageable, 1));

        when(findingRepository.findResultIdsByCodes(
                List.of(1L), EXPECTED_EXECUTION_ERROR_CODES))
                .thenReturn(List.of());

        PagedData<RubricResultSummaryDto> response =
                service.findByReport("f1", "r1", null, pageable);

        assertThat(response.content()).hasSize(1);
        assertThat(response.page()).isZero();
        assertThat(response.size()).isEqualTo(20);
        assertThat(response.totalElements()).isEqualTo(1);
        assertThat(response.totalPages()).isEqualTo(1);

        RubricResultSummaryDto dto = response.content().get(0);

        assertThat(dto.getRequestId()).isEqualTo(requestId);
        assertThat(dto.getResultId()).isEqualTo(1L);
        assertThat(dto.getRubricId()).isEqualTo("piqi.core");
        assertThat(dto.getRubricVersionId()).isEqualTo(10L);
        assertThat(dto.getStatus())
                .isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);

        assertThat(dto.getSubject().getFacilityId()).isEqualTo("f1");
        assertThat(dto.getSubject().getReportId()).isEqualTo("r1");
        assertThat(dto.getSubject().getPatientId()).isEqualTo("p1");

        assertThat(dto.getSummary().getErrorCount()).isZero();
        assertThat(dto.getSummary().getWarningCount()).isEqualTo(2);
        assertThat(dto.getSummary().getInformationCount()).isEqualTo(1);

        assertThat(dto.getTrace().getCompletedAt()).isEqualTo(completedAt);
        assertThat(dto.getTrace().getDurationMs()).isEqualTo(1000L);

        assertThat(dto.isHasExecutionErrors()).isFalse();

        verify(findingRepository).findResultIdsByCodes(
                List.of(1L), EXPECTED_EXECUTION_ERROR_CODES);

        verifyNoMoreInteractions(findingRepository);
        verifyNoInteractions(checkRepository);
    }

    @Test
    @DisplayName("filters rubric result summaries by patient and identifies execution errors")
    void returnsResultsByReportAndPatient() {
        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        RubricResult result = RubricResult.builder()
                .resultId(1L)
                .requestId(UUID.randomUUID())
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .facilityId("f1")
                .reportId("r1")
                .patientId("p2")
                .status(RubricResultStatus.UNACCEPTABLE)
                .errorCount(1)
                .build();

        when(resultRepository.findByFacilityIdAndReportIdAndPatientId(
                "f1", "r1", "p2", pageable))
                .thenReturn(new PageImpl<>(List.of(result), pageable, 1));

        when(findingRepository.findResultIdsByCodes(
                List.of(1L), EXPECTED_EXECUTION_ERROR_CODES))
                .thenReturn(List.of(1L));

        PagedData<RubricResultSummaryDto> response =
                service.findByReport("f1", "r1", "p2", pageable);

        assertThat(response.content()).hasSize(1);

        RubricResultSummaryDto dto = response.content().get(0);

        assertThat(dto.getSubject().getPatientId()).isEqualTo("p2");
        assertThat(dto.isHasExecutionErrors()).isTrue();

        verify(resultRepository).findByFacilityIdAndReportIdAndPatientId(
                "f1", "r1", "p2", pageable);

        verify(findingRepository).findResultIdsByCodes(
                List.of(1L), EXPECTED_EXECUTION_ERROR_CODES);

        verifyNoMoreInteractions(findingRepository);
        verifyNoInteractions(checkRepository);
    }

    @Test
    @DisplayName("returns an empty page when no rubric results exist for a report")
    void returnsEmptyPageForUnknownReport() {
        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        when(resultRepository.findByFacilityIdAndReportId(
                "f1", "unknown-report", pageable))
                .thenReturn(Page.empty(pageable));

        PagedData<RubricResultSummaryDto> response =
                service.findByReport(
                        "f1", "unknown-report", null, pageable);

        assertThat(response.content()).isEmpty();
        assertThat(response.totalElements()).isZero();
        assertThat(response.totalPages()).isZero();

        verifyNoInteractions(findingRepository, checkRepository);
    }

    @Test
    @DisplayName("a blank patient filter uses report-level retrieval")
    void blankPatientFilterUsesReportQuery() {
        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        when(resultRepository.findByFacilityIdAndReportId(
                "f1", "r1", pageable))
                .thenReturn(Page.empty(pageable));

        PagedData<RubricResultSummaryDto> response =
                service.findByReport("f1", "r1", " ", pageable);

        assertThat(response.content()).isEmpty();

        verify(resultRepository).findByFacilityIdAndReportId(
                "f1", "r1", pageable);
    }

    @Test
    @DisplayName("identifies execution errors independently for each result using one batched lookup")
    void identifiesExecutionErrorsForMixedResults() {
        PageRequest pageable = PageRequest.of(
                0, 20, Sort.by("resultId").ascending());

        RubricResult acceptableResult = RubricResult.builder()
                .resultId(1L)
                .requestId(UUID.randomUUID())
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .facilityId("f1")
                .reportId("r1")
                .patientId("p1")
                .status(RubricResultStatus.ACCEPTABLE)
                .errorCount(0)
                .build();

        RubricResult ordinaryValidationFailure = RubricResult.builder()
                .resultId(2L)
                .requestId(UUID.randomUUID())
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .facilityId("f1")
                .reportId("r1")
                .patientId("p2")
                .status(RubricResultStatus.UNACCEPTABLE)
                .errorCount(2)
                .build();

        RubricResult executionFailure = RubricResult.builder()
                .resultId(3L)
                .requestId(UUID.randomUUID())
                .rubricId("piqi.core")
                .rubricVersionId(10L)
                .facilityId("f1")
                .reportId("r1")
                .patientId("p3")
                .status(RubricResultStatus.UNACCEPTABLE)
                .errorCount(1)
                .build();

        when(resultRepository.findByFacilityIdAndReportId(
                "f1", "r1", pageable))
                .thenReturn(new PageImpl<>(
                        List.of(
                                acceptableResult,
                                ordinaryValidationFailure,
                                executionFailure),
                        pageable,
                        3));

        when(findingRepository.findResultIdsByCodes(
                List.of(1L, 2L, 3L), EXPECTED_EXECUTION_ERROR_CODES))
                .thenReturn(List.of(3L));

        PagedData<RubricResultSummaryDto> response =
                service.findByReport("f1", "r1", null, pageable);

        assertThat(response.content()).hasSize(3);
        assertThat(response.totalElements()).isEqualTo(3);
        assertThat(response.totalPages()).isEqualTo(1);

        assertThat(response.content())
                .extracting(RubricResultSummaryDto::getResultId)
                .containsExactly(1L, 2L, 3L);

        assertThat(response.content())
                .extracting(RubricResultSummaryDto::isHasExecutionErrors)
                .containsExactly(false, false, true);

        assertThat(response.content())
                .extracting(RubricResultSummaryDto::getStatus)
                .containsExactly(
                        RubricResultStatus.ACCEPTABLE,
                        RubricResultStatus.UNACCEPTABLE,
                        RubricResultStatus.UNACCEPTABLE);

        verify(findingRepository).findResultIdsByCodes(
                List.of(1L, 2L, 3L), EXPECTED_EXECUTION_ERROR_CODES);

        verifyNoMoreInteractions(findingRepository);
        verifyNoInteractions(checkRepository);
    }
}