package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.*;
import com.lantanagroup.link.validation.services.execution.CheckExecutionResult;
import com.lantanagroup.link.validation.services.execution.EvaluatedFinding;
import com.lantanagroup.link.validation.services.scoring.ScoringPolicyResolver;
import lombok.RequiredArgsConstructor;
import lombok.extern.slf4j.Slf4j;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.info.BuildProperties;
import org.springframework.stereotype.Component;

import java.time.OffsetDateTime;
import java.util.*;

@Component
@RequiredArgsConstructor
@Slf4j
public class ResultEnvelopeAssembler {

    private final ObjectMapper objectMapper;
    private final ScoreAggregator scoreAggregator;
    private final ScoringPolicyResolver scoringPolicyResolver;
    private final ValidationPolicyConfig policyConfig;

    // Optional because BuildProperties is unavailable when build-info has not been generated,
// such as running directly from an IDE or certain tests.
    @Autowired(required = false)
    private BuildProperties buildProperties;

    public AssembleOutput assemble(
            ExecutionContext ctx,
            RubricVersion version,
            List<EvaluatedFinding> evaluated,
            List<CheckExecutionResult> checkResults,
            Map<String, Double> checkDurationsMs,
            OffsetDateTime completedAt) {

        long durationMs = completedAt.toInstant().toEpochMilli() - ctx.getRequestedAt().toInstant().toEpochMilli();

        double checkWorkMs = checkDurationsMs == null ? 0.0
                : Math.round(checkDurationsMs.values().stream().filter(Objects::nonNull)
                        .mapToDouble(Double::doubleValue).sum() * 100) / 100.0;

        Scored scored =
                score(ScoringPolicyDto.from(version.getScoringPolicyJson(), objectMapper), evaluated, checkResults);
        ScoringPolicyDto scoringPolicy = scored.policy();
        ScoreCardDto score = scored.score();
        SummaryDto summary = scored.summary();

        ValidationPolicyConfig.Response responseConfig = policyConfig.getResponse();

        // finding_id/result_id are DB-sequence-generated on persist (see RubricResultPersister); the
        // DTOs below get their id backfilled by the caller once the entities have been saved.
        List<FindingDto> findingDtos = new ArrayList<>(evaluated.size());
        List<RubricFinding> findingEntities = new ArrayList<>(evaluated.size());
        for (EvaluatedFinding f : evaluated) {
            RawFinding r = f.raw();
            findingDtos.add(toDto(f, r, responseConfig));
            findingEntities.add(RubricFinding.builder()
                    .checkId(r.getCheckId())
                    .dimension(r.getDimension())
                    // Effective severity, so persisted findings reconcile with the persisted status, and the
                    // pre-override severity, so they also reconcile with the summary counts.
                    .severity(f.effectiveSeverity())
                    .originalSeverity(f.originalSeverity())
                    .code(r.getCode())
                    .message(r.getMessage())
                    .location(r.getLocation())
                    .expression(r.getExpression())
                    .build());
        }

        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                .requestId(ctx.getRequestId())
                .correlationId(ctx.getCorrelationId())
                .rubricId(version.getRubricId())
                .rubricVersion(version.getSemver())
                .rubricVersionHash(version.getChecksum())
                .scoringPolicyType(scoringPolicy.getType())
                .scoringPolicyRollup(scored.rollup())
                .subject(ctx.getSubject())
                .status(score.getInterpretation())
                .score(score)
                .summary(summary)
                .findings(findingDtos)
                .supportingArtifacts(List.of())
                .trace(TraceDto.builder()
                        .requestedAt(ctx.getRequestedAt())
                        .completedAt(completedAt)
                        .durationMs(durationMs)
                        .checkDurationsMs(checkDurationsMs)
                        .checkWorkMs(checkWorkMs)
                        .validatorVersion(buildProperties != null ? buildProperties.getVersion() : "UNKNOWN")
                        .build())
                .build();

        RubricResult resultEntity = RubricResult.builder()
                .requestId(ctx.getRequestId())
                .rubricId(version.getRubricId())
                .rubricVersionId(version.getRubricVersionId())
                .status(score.getInterpretation())
                .scoreJson(writeJson(score))
                // null unless the policy is numeric and produced a score
                .scoreValue(score.getValueInPercentage())
                .errorCount(summary.getErrorCount())
                .warningCount(summary.getWarningCount())
                .informationCount(summary.getInformationCount())
                .correlationId(ctx.getCorrelationId())
                .requestor(ctx.getRequestor())
                .facilityId(ctx.getSubject() != null ? ctx.getSubject().getFacilityId() : null)
                .patientId(ctx.getSubject() != null ? ctx.getSubject().getPatientId() : null)
                .reportId(ctx.getSubject() != null ? ctx.getSubject().getReportId() : null)
                .workflowTag(ctx.getSubject() != null ? ctx.getSubject().getWorkflow() : null)
                .stage(ctx.getSubject() != null ? ctx.getSubject().getStage() : null)
                .requestedAt(ctx.getRequestedAt())
                .completedAt(completedAt)
                .durationMs(durationMs)
                .build();

        return new AssembleOutput(envelope, resultEntity, findingEntities);
    }

    /**
     * What a scoring policy makes of checks' results: the verdict and score card, and the counts of their findings.
     * An evaluation of a rubric and a test of checks both report these.
     *
     * @param policy       the policy as the rubric or the request gives it; the configured defaults fill in what it
     *                     leaves out
     * @param evaluated    every finding of the checks that ran
     * @param checkResults one per top-level check that ran
     */
    public Scored score(ScoringPolicyDto policy, List<EvaluatedFinding> evaluated,
                        List<CheckExecutionResult> checkResults) {
        ScoringPolicyDto resolved = scoringPolicyResolver.resolve(policy);
        ScoreCardDto score = scoreAggregator.aggregate(checkResults, resolved);
        // Summary counts stay on the pre-override severities so the summary reconciles with what
        // the checks actually emitted; the override's effect shows in the score and per finding.
        SummaryDto summary = SummaryDto.builder()
                .errorCount(countBy(evaluated, Severity.ERROR))
                .warningCount(countBy(evaluated, Severity.WARNING))
                .informationCount(countBy(evaluated, Severity.INFORMATION))
                .build();
        return new Scored(resolved, score, summary);
    }

    /**
     * @param policy the policy applied, with the configured defaults filled in
     */
    public record Scored(ScoringPolicyDto policy, ScoreCardDto score, SummaryDto summary) {

        /**
         * The rollup to report: PASS_FAIL and the numeric types have none (see ScoreAggregator.aggregatePassFail),
         * so it is left out rather than the one ScoringPolicyResolver defaults in for other types.
         */
        public RollupStrategy rollup() {
            return policy.getType().isRollupRequired() ? policy.getRollup() : null;
        }
    }

    private FindingDto toDto(EvaluatedFinding f, RawFinding r,
                             ValidationPolicyConfig.Response responseConfig) {
        FindingDto.FindingDtoBuilder builder = FindingDto.builder()
                .checkId(r.getCheckLocalId())
                .dimension(r.getDimension())
                .severity(f.effectiveSeverity())
                .emittedSeverity(f.originalSeverity())
                .code(r.getCode())
                .message(r.getMessage())
                .location(r.getLocation())
                .expression(r.getExpression());

        if (!f.hasCategories()) {
            return builder.build();
        }
        builder.acceptable(f.acceptable());
        if (responseConfig.isIncludeOriginalSeverity()) {
            builder.originalSeverity(f.originalSeverity());
            if (f.severityWasOverridden()) {
                builder.overriddenSeverity(f.effectiveSeverity());
            }
        }
        if (responseConfig.isIncludeCategoryIds()) {
            builder.categoryIds(f.categoryIds());
            builder.governingCategoryId(f.governingCategoryId());
        }
        return builder.build();
    }

    private int countBy(List<EvaluatedFinding> findings, Severity sev) {
        return (int) findings.stream().filter(f -> f.originalSeverity() == sev).count();
    }

    private String writeJson(Object value) {
        try {
            return objectMapper.writeValueAsString(value);
        } catch (Exception e) {
            log.error("Failed to write JSON for {}", value.getClass().getSimpleName(), e);
            return null;
        }
    }

    public record AssembleOutput(
            ValidationResultEnvelope envelope,
            RubricResult resultEntity,
            List<RubricFinding> findingEntities) {}
}
