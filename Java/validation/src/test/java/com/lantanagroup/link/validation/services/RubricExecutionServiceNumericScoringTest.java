package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.EvaluateRequestDto;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.models.RubricVersionSnapshot;
import com.lantanagroup.link.validation.models.ScoreBreakdownEntryDto;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.categoryoverride.CategoryOverrideEngine;
import com.lantanagroup.link.validation.services.categoryoverride.CategorySequenceProvider;
import com.lantanagroup.link.validation.services.execution.BundleReferenceResolver;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import com.lantanagroup.link.validation.services.scoring.FindingStatusResolver;
import com.lantanagroup.link.validation.services.scoring.ScoringPolicyResolver;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;

import java.util.ArrayList;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyList;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

/**
 * Numeric scoring through {@link RubricExecutionService} with the real assembler and aggregator. The version is
 * rebuilt from its cache snapshot, so this also covers weights surviving the cache.
 */
class RubricExecutionServiceNumericScoringTest {

    private final RubricVersionResolver resolver = mock(RubricVersionResolver.class);
    private final CheckExecutorRegistry registry = mock(CheckExecutorRegistry.class);
    private final RubricResultPersister resultPersister = mock(RubricResultPersister.class);
    private final ObjectMapper objectMapper = new ObjectMapper();
    private final ValidationPolicyConfig policyConfig = new ValidationPolicyConfig();
    private final ScoreAggregator scoreAggregator = new ScoreAggregator(new FindingStatusResolver());
    private final ResultEnvelopeAssembler assembler = new ResultEnvelopeAssembler(
            objectMapper, scoreAggregator, new ScoringPolicyResolver(policyConfig, objectMapper), policyConfig);
    private final CategoryOverrideEngine overrideEngine = new CategoryOverrideEngine(
            mock(CategorizationService.class), new CategorySequenceProvider(objectMapper), policyConfig);
    private final RubricExecutionService service = new RubricExecutionService(
            resolver, mock(RubricVersionRepository.class), registry, assembler, overrideEngine,
            scoreAggregator, resultPersister, FhirContext.forR4(), objectMapper,
            Runnable::run, new BundleReferenceResolver(), false);

    private static RubricCheck check(long id, String localId, PiqiDimension dimension, Integer weight) {
        return RubricCheck.builder().checkId(id).rubricVersionId(1L).checkLocalId(localId)
                .type(CheckType.FHIRPATH).dimension(dimension)
                .parametersJson("{\"expression\":\"true\"}").ordinal((int) id).enabled(true).weight(weight).build();
    }

    private static RawFinding finding(RubricCheck c, Severity severity, boolean notEvaluated) {
        return RawFinding.builder().checkLocalId(c.getCheckLocalId()).dimension(c.getDimension())
                .severity(severity).code("x").message("m").location("Patient").notEvaluated(notEvaluated).build();
    }

    /**
     * A (weight 2) passes, B warns, C only has INFORMATION findings (no weight, so 1), D can't be evaluated and
     * E (weight 5) throws. (2 + 0.5 + 1) / 4 = 87.50
     */
    private ValidationResultEnvelope evaluate(String scoringPolicyJson) throws Exception {
        RubricVersion entity = RubricVersion.builder().rubricVersionId(1L).rubricId("piqi.numeric").semver("1.0.0")
                .status(RubricVersionStatus.PUBLISHED).checksum("abc").scoringPolicyJson(scoringPolicyJson).build();
        RubricCheck a = check(1, "A", PiqiDimension.CONFORMANCE, 2);
        RubricCheck b = check(2, "B", PiqiDimension.TERMINOLOGY, 1);
        RubricCheck c = check(3, "C", PiqiDimension.CONFORMANCE, null);
        RubricCheck d = check(4, "D", PiqiDimension.COMPLETENESS, 1);
        RubricCheck e = check(5, "E", PiqiDimension.CONFORMANCE, 5);

        RubricVersionSnapshot snapshot = RubricVersionSnapshot.from(entity, List.of(a, b, c, d, e));
        when(resolver.resolve("piqi.numeric", "1.0.0", true)).thenReturn(
                new RubricVersionResolver.ResolvedRubric(snapshot.toVersionEntity(), snapshot.toCheckEntities()));

        CheckExecutor executor = mock(CheckExecutor.class);
        when(executor.execute(any(RubricCheck.class), any(ExecutionContext.class))).thenAnswer(inv -> {
            RubricCheck check = inv.getArgument(0);
            return switch (check.getCheckLocalId()) {
                case "B" -> new ArrayList<>(List.of(finding(check, Severity.WARNING, false)));
                case "C" -> new ArrayList<>(List.of(finding(check, Severity.INFORMATION, false)));
                case "D" -> new ArrayList<>(List.of(finding(check, Severity.WARNING, true)));
                case "E" -> throw new IllegalStateException("boom");
                default -> new ArrayList<RawFinding>();
            };
        });
        when(registry.get(eq(CheckType.FHIRPATH))).thenReturn(executor);

        JsonNode payload = objectMapper.readTree("{\"resourceType\":\"Patient\",\"id\":\"p1\"}");
        return service.evaluate("piqi.numeric", "1.0.0", EvaluateRequestDto.builder()
                .subject(SubjectDto.builder().facilityId("f1").build()).payload(payload).build(), true, "corr");
    }

    private RubricResult persisted() {
        ArgumentCaptor<RubricResult> captor = ArgumentCaptor.forClass(RubricResult.class);
        verify(resultPersister).persist(captor.capture(), anyList());
        return captor.getValue();
    }

    @Test
    @DisplayName("check type: 87.50, crashed E left out and INCONCLUSIVE, weights survive the cache, value persisted")
    void numericCheckScorecard() throws Exception {
        ValidationResultEnvelope envelope = evaluate("{\"type\":\"piqi-check-score\"}");

        assertThat(envelope.getStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        assertThat(envelope.getScore().getValueInPercentage()).isEqualByComparingTo("87.50");
        assertThat(envelope.getScore().getByCheck())
                .containsEntry("A", RubricResultStatus.ACCEPTABLE)
                .containsEntry("B", RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)
                .containsEntry("C", RubricResultStatus.ACCEPTABLE_WITH_INFORMATION)
                .containsEntry("D", RubricResultStatus.INCONCLUSIVE)
                .containsEntry("E", RubricResultStatus.INCONCLUSIVE);
        assertThat(envelope.getScore().getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId)
                .containsExactly("B", "A", "C", "D", "E");
        assertThat(envelope.getScore().getBreakdown().get(4).getWeight()).isEqualTo(5);
        // crash finding is still reported
        assertThat(envelope.getFindings()).anyMatch(f -> "check-execution-error".equals(f.getCode())
                && "E".equals(f.getCheckId()) && f.getSeverity() == Severity.ERROR);
        assertThat(envelope.getSummary().getErrorCount()).isEqualTo(1);
        // no rollup on the numeric types
        assertThat(envelope.getScoringPolicyRollup()).isNull();

        RubricResult result = persisted();
        assertThat(result.getScoreValue()).isEqualByComparingTo("87.50");
        assertThat(result.getStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        assertThat(result.getScoreJson()).contains("\"totalWeight\":4")
                .contains("\"totalEarnedWeight\":3.5").contains("\"valueInPercentage\":87.50").contains("\"breakdown\":[");
    }

    @Test
    @DisplayName("dimension type: same value and verdict, grouped by dimension")
    void numericDimensionScorecard() throws Exception {
        ValidationResultEnvelope envelope = evaluate("{\"type\":\"piqi-dimension-score\"}");

        assertThat(envelope.getStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
        assertThat(envelope.getScore().getValueInPercentage()).isEqualByComparingTo("87.50");
        assertThat(envelope.getScore().getByCheck()).isNull();
        assertThat(envelope.getScore().getByDimension())
                .containsEntry(PiqiDimension.CONFORMANCE, RubricResultStatus.ACCEPTABLE_WITH_INFORMATION)
                // B earns 0.5 of 1: 50.00, below 70
                .containsEntry(PiqiDimension.TERMINOLOGY, RubricResultStatus.UNACCEPTABLE)
                .containsEntry(PiqiDimension.COMPLETENESS, RubricResultStatus.INCONCLUSIVE);
        ScoreBreakdownEntryDto conformance = envelope.getScore().getBreakdown().stream()
                .filter(r -> r.getDimension() == PiqiDimension.CONFORMANCE).findFirst().orElseThrow();
        // A (2) + C (1); the crashed E (5) is left out
        assertThat(conformance.getWeight()).isEqualTo(3);
        assertThat(conformance.getEarnedWeight()).isEqualByComparingTo("3.0");
        assertThat(persisted().getScoreValue()).isEqualByComparingTo("87.50");
    }

    @Test
    @DisplayName("thresholds and warningCredit from the stored policy are applied")
    void storedThresholdsApplied() throws Exception {
        // credit 0: (2 + 0 + 1) / 4 = 75.00; acceptable at 75
        ValidationResultEnvelope envelope = evaluate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":75,\"acceptableWithWarnings\":50},\"warningCredit\":0}");
        assertThat(envelope.getScore().getValueInPercentage()).isEqualByComparingTo("75.00");
        assertThat(envelope.getStatus()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_INFORMATION);
    }

    @Test
    @DisplayName("the same checks under piqi-check-status are unchanged: the crash is UNACCEPTABLE, no value")
    void existingTypeUnchanged() throws Exception {
        ValidationResultEnvelope envelope = evaluate("{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\"}");
        assertThat(envelope.getStatus()).isEqualTo(RubricResultStatus.UNACCEPTABLE);
        assertThat(envelope.getScore().getByCheck()).containsEntry("E", RubricResultStatus.UNACCEPTABLE);
        assertThat(envelope.getScore().getValueInPercentage()).isNull();
        assertThat(envelope.getScore().getBreakdown()).isNull();
        assertThat(envelope.getScoringPolicyRollup()).isNotNull();
        RubricResult result = persisted();
        assertThat(result.getScoreValue()).isNull();
        assertThat(result.getScoreJson()).doesNotContain("valueInPercentage").doesNotContain("totalWeight")
                .doesNotContain("totalEarnedWeight").doesNotContain("breakdown");
    }
}
