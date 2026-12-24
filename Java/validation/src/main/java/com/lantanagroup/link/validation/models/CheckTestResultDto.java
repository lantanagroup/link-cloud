package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.lantanagroup.link.validation.enums.CheckTestOutcome;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.enums.Severity;

import java.util.List;

/**
 * What trying checks came to. The scoring fields are those of a dry run ({@link ValidationResultEnvelope}), with the
 * same names and values; all of them are null when no check ran.
 *
 * @param correlationId       the X-Correlation-Id the request carried, if any
 * @param status              the scoring policy's verdict on the checks that ran
 * @param scoringPolicyType   the policy applied
 * @param scoringPolicyRollup its rollup; null for the types that have none
 * @param score               the score card the policy made
 * @param summary             the findings of the checks that ran, counted by the severity the checks gave them
 * @param results             one per check that ran, in the order the request listed them; disabled checks are not
 *                            listed
 * @param checkCounts         how many top-level checks there were, by outcome
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record CheckTestResultDto(String correlationId, RubricResultStatus status, ScoringPolicyType scoringPolicyType,
                                 RollupStrategy scoringPolicyRollup, ScoreCardDto score, SummaryDto summary,
                                 List<CheckResult> results, CheckCounts checkCounts) {

    /**
     * One check's result.
     *
     * @param severity the check's severityOverride
     * @param note     a plain-English detail: why it could not be evaluated, or the error it failed with
     * @param children for a VALUESET check in combinator mode, each child check's own result, in order
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record CheckResult(String checkId, CheckType type, PiqiDimension dimension, Severity severity,
                              CheckTestOutcome outcome, String note, long durationMs, List<Finding> findings,
                              List<ChildResult> children) {
    }

    /** One child check's result. The parent's dimension and severity apply to it. */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record ChildResult(String checkId, CheckType type, CheckTestOutcome outcome, String note, long durationMs,
                              List<Finding> findings, List<ChildResult> children) {
    }

    /**
     * One finding.
     *
     * @param severity   its severity after the category override, as scoring sees it
     * @param location   where in the sample, when known
     * @param expression the expression that failed, when one applies
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record Finding(Severity severity, String code, String message, String location, String expression) {
    }

    /** Top-level checks only: {@code pass + fail + skipped + error + disabled = total}. */
    public record CheckCounts(int total, int pass, int fail, int skipped, int error, int disabled) {
    }
}
