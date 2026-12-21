package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.annotation.JsonInclude;
import com.lantanagroup.link.validation.enums.CheckTestOutcome;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;

import java.util.List;

/**
 * What trying checks against the sample came to.
 *
 * @param correlationId the X-Correlation-Id the request carried, if any
 * @param results       one per check that ran, in the order the request listed them; disabled checks are not listed
 * @param checkCounts   how many top-level checks there were, by outcome
 */
@JsonInclude(JsonInclude.Include.NON_NULL)
public record CheckTestResultDto(String correlationId, List<CheckResult> results, CheckCounts checkCounts) {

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
