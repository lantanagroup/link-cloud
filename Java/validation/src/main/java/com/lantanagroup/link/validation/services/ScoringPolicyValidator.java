package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.JsonNode;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.services.scoring.NumericScoreAggregator;
import org.springframework.stereotype.Component;

import java.math.BigDecimal;
import java.util.List;
import java.util.Set;
/**
 * Validates the declarative {@code scoringPolicy} block of a rubric definition
 * (see Rubric JSON Field Reference §10/§11). The policy is not consumed by any
 * evaluation code yet, so register-time validation is the only gate keeping the
 * stored contract trustworthy: the block is required, allowed keys are exactly
 * {@code type} and {@code rollup}, with values restricted to the documented slugs.
 * {@code rollup} is required for {@code piqi-dimension-status} and
 * {@code piqi-check-status} (both roll a collection of statuses up into one), but is optional
 * for {@code piqi-pass-fail} — {@code ScoreAggregator.aggregatePassFail} never reads it, since
 * WORST_OF/BEST_OF/MAJORITY/etc. are scorecard rollup concepts that don't apply to a single
 * check-based pass/fail verdict.
 * <p>
 * The numeric types ({@code piqi-check-score}, {@code piqi-dimension-score}) don't take a {@code rollup}. They accept optional
 * {@code thresholds} and {@code warningCredit}, and their checks an optional {@code weight}; those fields are
 * rejected on the other types.
 */
@Component
public class ScoringPolicyValidator {

    // value out of range
    public static final String NUMERIC_VALUE_INVALID = "NUMERIC_VALUE_INVALID";
    // numeric-only field used on another policy type, or on a combinator child
    public static final String NUMERIC_FIELD_NOT_ALLOWED = "NUMERIC_FIELD_NOT_ALLOWED";

    private static final Set<String> ALLOWED_KEYS = Set.of("type", "rollup", "thresholds", "warningCredit");
    private static final Set<String> NUMERIC_ONLY_KEYS = Set.of("thresholds", "warningCredit");
    private static final Set<String> THRESHOLD_KEYS = Set.of("acceptable", "acceptableWithWarnings");
    // the ranges a numeric rubric's values must be in, which the settings tell a client
    public static final int THRESHOLD_MIN = 0;
    public static final int THRESHOLD_MAX = 100;
    public static final BigDecimal WARNING_CREDIT_MIN = BigDecimal.ZERO;
    public static final BigDecimal WARNING_CREDIT_MAX = BigDecimal.ONE;
    public static final int WARNING_CREDIT_MAX_DECIMALS = 2;
    public static final int WEIGHT_MIN = 1;
    public static final int WEIGHT_MAX = 100;

    public void validate(JsonNode scoringPolicy, List<String> errors) {
        if (scoringPolicy == null || scoringPolicy.isNull()) {
            errors.add("scoringPolicy: is required");
            return;
        }
        if (!scoringPolicy.isObject()) {
            errors.add("scoringPolicy: must be a JSON object");
            return;
        }

        scoringPolicy.fieldNames().forEachRemaining(key -> {
            if (!ALLOWED_KEYS.contains(key)) {
                errors.add("scoringPolicy: unknown property '" + key + "'");
            }
        });

        JsonNode type = scoringPolicy.get("type");
        ScoringPolicyType resolvedType = null;
        if (type == null || !type.isTextual() || ScoringPolicyType.fromValue(type.asText()).isEmpty()) {
            errors.add("scoringPolicy.type: is required and must be one of " + ScoringPolicyType.allowedValues());
        } else {
            resolvedType = ScoringPolicyType.fromValue(type.asText()).orElse(null);
        }

        if (resolvedType != null && resolvedType.isNumeric()) {
            validateNumeric(scoringPolicy, resolvedType, errors);
            return;
        }
        if (resolvedType != null) {
            for (String key : NUMERIC_ONLY_KEYS) {
                if (scoringPolicy.has(key)) {
                    errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": scoringPolicy." + key
                            + ": allowed only for the numeric scoring policy types, not " + resolvedType.getValue());
                }
            }
        }

        JsonNode rollup = scoringPolicy.get("rollup");
        if (resolvedType == ScoringPolicyType.PIQI_PASS_FAIL) {
            // rollup means nothing for a single pass/fail verdict ΓÇö reject its presence outright
            // rather than silently ignoring it, so a rubric author isn't misled into thinking it
            // has an effect it doesn't.
            if (rollup != null && !rollup.isNull()) {
                errors.add("scoringPolicy.rollup: must not be present for " + resolvedType.getValue()
                        + " (rollup strategies apply only to the status types)");
            }
        } else if (rollup == null) {
            errors.add("scoringPolicy.rollup: is required and must be one of " + RollupStrategy.allowedValues());
        } else if (!rollup.isTextual() || RollupStrategy.fromValue(rollup.asText()).isEmpty()) {
            errors.add("scoringPolicy.rollup: must be one of " + RollupStrategy.allowedValues());
        }
    }

    /**
     * Weights are only allowed on top-level checks of a numeric rubric, as whole numbers 1-100. A combinator
     * scores as one check, so its child checks can't have one.
     */
    public void validateWeights(JsonNode scoringPolicy, List<CheckDto> checks, List<String> errors) {
        if (checks == null) {
            return;
        }
        ScoringPolicyType type = scoringPolicy != null && scoringPolicy.path("type").isTextual()
                ? ScoringPolicyType.fromValue(scoringPolicy.path("type").asText()).orElse(null)
                : null;
        boolean numeric = type != null && type.isNumeric();
        for (CheckDto check : checks) {
            String label = check.getId() != null ? check.getId() : "<no id>";
            BigDecimal weight = check.getWeight();
            if (weight != null) {
                if (!numeric) {
                    // unknown type is reported elsewhere
                    if (type != null) {
                        errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": checks[" + label + "].weight: allowed only for the "
                                + "numeric scoring policy types, not " + type.getValue());
                    }
                } else if (!isWholeNumber(weight) || weight.compareTo(BigDecimal.valueOf(WEIGHT_MIN)) < 0
                        || weight.compareTo(BigDecimal.valueOf(WEIGHT_MAX)) > 0) {
                    errors.add(NUMERIC_VALUE_INVALID + ": checks[" + label + "].weight: must be a whole number from "
                            + WEIGHT_MIN + " to " + WEIGHT_MAX + " (got " + weight.toPlainString() + ")");
                }
            }
            rejectChildWeights(check.getParameters(), "checks[" + label + "]", errors);
        }
    }

    private void rejectChildWeights(JsonNode params, String label, List<String> errors) {
        JsonNode children = params != null ? params.get("checks") : null;
        if (children == null || !children.isArray()) {
            return;
        }
        for (int i = 0; i < children.size(); i++) {
            JsonNode child = children.get(i);
            String childLabel = label + ".parameters.checks[" + i + "]";
            if (child.has("weight")) {
                errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": " + childLabel
                        + ".weight: not allowed on a combinator child check; weight the combinator itself");
            }
            rejectChildWeights(child.get("parameters"), childLabel, errors);
        }
    }

    private void validateNumeric(JsonNode scoringPolicy, ScoringPolicyType type, List<String> errors) {
        if (scoringPolicy.has("rollup")) {
            errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": scoringPolicy.rollup: must not be present for " + type.getValue()
                    + " (the verdict comes from the score and thresholds)");
        }

        BigDecimal acceptable = NumericScoreAggregator.DEFAULT_ACCEPTABLE;
        BigDecimal acceptableWithWarnings = NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS;
        boolean thresholdsValid = true;
        JsonNode thresholds = scoringPolicy.get("thresholds");
        if (thresholds != null) {
            if (!thresholds.isObject()) {
                errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds: must be an object");
                thresholdsValid = false;
            } else {
                thresholds.fieldNames().forEachRemaining(key -> {
                    if (!THRESHOLD_KEYS.contains(key)) {
                        errors.add("scoringPolicy.thresholds: unknown property '" + key + "'");
                    }
                });
                BigDecimal a = percentage(thresholds.get("acceptable"), "scoringPolicy.thresholds.acceptable", errors);
                BigDecimal w = percentage(thresholds.get("acceptableWithWarnings"),
                        "scoringPolicy.thresholds.acceptableWithWarnings", errors);
                thresholdsValid = (a != null || !thresholds.has("acceptable"))
                        && (w != null || !thresholds.has("acceptableWithWarnings"));
                if (a != null) acceptable = a;
                if (w != null) acceptableWithWarnings = w;
            }
        }
        // compare after applying defaults, e.g. acceptable: 60 on its own fails against the default 70
        if (thresholdsValid && acceptableWithWarnings.compareTo(acceptable) >= 0) {
            errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds: acceptableWithWarnings ("
                    + acceptableWithWarnings.toPlainString() + ") must be below acceptable ("
                    + acceptable.toPlainString() + "), after defaults of "
                    + NumericScoreAggregator.DEFAULT_ACCEPTABLE + " / "
                    + NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS + " are filled in");
        }

        JsonNode warningCredit = scoringPolicy.get("warningCredit");
        if (warningCredit != null) {
            if (!warningCredit.isNumber()
                    || warningCredit.decimalValue().compareTo(WARNING_CREDIT_MIN) < 0
                    || warningCredit.decimalValue().compareTo(WARNING_CREDIT_MAX) > 0
                    || warningCredit.decimalValue().stripTrailingZeros().scale() > WARNING_CREDIT_MAX_DECIMALS) {
                errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.warningCredit: must be a number from "
                        + WARNING_CREDIT_MIN + " to " + WARNING_CREDIT_MAX + " with at most "
                        + WARNING_CREDIT_MAX_DECIMALS + " decimals (got " + warningCredit + ")");
            }
        }
    }

    private BigDecimal percentage(JsonNode node, String path, List<String> errors) {
        if (node == null) {
            return null;
        }
        // a whole number: 90 and 90.0 are taken, 90.5 is not
        if (!node.isNumber() || !isWholeNumber(node.decimalValue())
                || node.decimalValue().compareTo(BigDecimal.valueOf(THRESHOLD_MIN)) < 0
                || node.decimalValue().compareTo(BigDecimal.valueOf(THRESHOLD_MAX)) > 0) {
            errors.add(NUMERIC_VALUE_INVALID + ": " + path + ": must be a whole number from " + THRESHOLD_MIN + " to "
                    + THRESHOLD_MAX + " (got " + node + ")");
            return null;
        }
        return node.decimalValue();
    }

    private static boolean isWholeNumber(BigDecimal value) {
        return value.signum() == 0 || value.stripTrailingZeros().scale() <= 0;
    }
}
