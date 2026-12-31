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

import static com.lantanagroup.link.validation.utils.BoundedErrors.shown;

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
 * The numeric types ({@code piqi-check-score}, {@code piqi-dimension-score}) don't take a {@code rollup}. They accept
 * optional {@code thresholds} and {@code warningCredit}, and their checks an optional {@code weight}; those fields are
 * rejected on the other types. An optional field given as null counts as not given.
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
    // the ranges a numeric rubric's values must be in, which the settings tell a client.
    // a score of 0 (every check failed) must stay UNACCEPTABLE, so the lower threshold starts at 1 and the upper,
    // which is above it, at 2
    public static final int ACCEPTABLE_MIN = 2;
    public static final int ACCEPTABLE_WITH_WARNINGS_MIN = 1;
    public static final int THRESHOLD_MAX = 100;
    public static final BigDecimal WARNING_CREDIT_MIN = BigDecimal.ZERO;
    public static final BigDecimal WARNING_CREDIT_MAX = BigDecimal.ONE;
    public static final int WARNING_CREDIT_MAX_DECIMALS = 1;
    public static final int WEIGHT_MIN = 1;
    public static final int WEIGHT_MAX = 100;
    // beyond this many places a number is written with its exponent: 1e999999999 in full is a billion digits
    private static final int MAX_PLAIN_SCALE = 20;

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
                errors.add("scoringPolicy: unknown property '" + shown(key) + "'");
            }
        });

        ScoringPolicyType type = typeOf(scoringPolicy);
        if (type == null) {
            errors.add("scoringPolicy.type: is required and must be one of " + ScoringPolicyType.allowedValues());
        } else if (type.isNumeric()) {
            validateNumeric(scoringPolicy, type, errors);
            return;
        } else {
            rejectNumericOnlyKeys(scoringPolicy, type, errors);
        }
        validateRollup(scoringPolicy.get("rollup"), type, errors);
    }

    /** The policy's type, or null when it has none that is known. */
    private static ScoringPolicyType typeOf(JsonNode scoringPolicy) {
        JsonNode type = scoringPolicy != null ? scoringPolicy.get("type") : null;
        return type != null && type.isTextual() ? ScoringPolicyType.fromValue(type.asText()).orElse(null) : null;
    }

    private static void rejectNumericOnlyKeys(JsonNode scoringPolicy, ScoringPolicyType type, List<String> errors) {
        for (String key : NUMERIC_ONLY_KEYS) {
            if (scoringPolicy.hasNonNull(key)) {
                errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": scoringPolicy." + key
                        + ": allowed only for the numeric scoring policy types, not " + type.getValue());
            }
        }
    }

    private static void validateRollup(JsonNode rollup, ScoringPolicyType type, List<String> errors) {
        if (type == ScoringPolicyType.PIQI_PASS_FAIL) {
            // rollup means nothing for a single pass/fail verdict — reject its presence outright
            // rather than silently ignoring it, so a rubric author isn't misled into thinking it
            // has an effect it doesn't.
            if (isGiven(rollup)) {
                errors.add("scoringPolicy.rollup: must not be present for " + type.getValue()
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
        ScoringPolicyType type = typeOf(scoringPolicy);
        for (CheckDto check : checks) {
            String path = "checks[" + (check.getId() != null ? check.getId() : "<no id>") + "]";
            // an unknown type is reported elsewhere, and says nothing about whether a weight is allowed
            if (check.getWeight() != null && type != null) {
                validateWeight(check.getWeight(), type, path + ".weight", errors);
            }
            rejectChildWeights(check.getParameters(), path, errors, 0);
        }
    }

    private static void validateWeight(BigDecimal weight, ScoringPolicyType type, String path, List<String> errors) {
        if (!type.isNumeric()) {
            errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": " + path + ": allowed only for the "
                    + "numeric scoring policy types, not " + type.getValue());
        } else if (!isWholeNumberFrom(weight, WEIGHT_MIN, WEIGHT_MAX)) {
            errors.add(NUMERIC_VALUE_INVALID + ": " + path + ": must be a whole number from "
                    + WEIGHT_MIN + " to " + WEIGHT_MAX + " (got " + shown(plain(weight)) + ")");
        }
    }

    // Stops at the depth RubricDefinitionValidator refuses, so nothing deeper can be accepted. Each level makes the
    // label longer, and without a limit the messages grow far beyond the request.
    private void rejectChildWeights(JsonNode params, String label, List<String> errors, int depth) {
        if (depth >= RubricDefinitionValidator.MAX_COMBINATOR_DEPTH) {
            return;
        }
        JsonNode children = params != null ? params.get("checks") : null;
        if (children == null || !children.isArray()) {
            return;
        }
        for (int i = 0; i < children.size(); i++) {
            JsonNode child = children.get(i);
            String childLabel = label + ".parameters.checks[" + i + "]";
            if (child.hasNonNull("weight")) {
                errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": " + childLabel
                        + ".weight: not allowed on a combinator child check; weight the combinator itself");
            }
            rejectChildWeights(child.get("parameters"), childLabel, errors, depth + 1);
        }
    }

    private void validateNumeric(JsonNode scoringPolicy, ScoringPolicyType type, List<String> errors) {
        if (scoringPolicy.hasNonNull("rollup")) {
            errors.add(NUMERIC_FIELD_NOT_ALLOWED + ": scoringPolicy.rollup: must not be present for " + type.getValue()
                    + " (the verdict comes from the score and thresholds)");
        }

        validateThresholds(scoringPolicy.get("thresholds"), errors);
        validateWarningCredit(scoringPolicy.get("warningCredit"), errors);
    }

    private void validateThresholds(JsonNode thresholds, List<String> errors) {
        if (!isGiven(thresholds)) {
            return; // the defaults are in order
        }
        if (!thresholds.isObject()) {
            errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds: must be an object");
            return;
        }
        thresholds.fieldNames().forEachRemaining(key -> {
            if (!THRESHOLD_KEYS.contains(key)) {
                errors.add("scoringPolicy.thresholds: unknown property '" + shown(key) + "'");
            }
        });
        BigDecimal acceptable = thresholdOrDefault(thresholds, "acceptable", ACCEPTABLE_MIN,
                NumericScoreAggregator.DEFAULT_ACCEPTABLE, errors);
        BigDecimal acceptableWithWarnings = thresholdOrDefault(thresholds, "acceptableWithWarnings",
                ACCEPTABLE_WITH_WARNINGS_MIN, NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS, errors);
        // compare after applying defaults, e.g. acceptable: 60 on its own fails against the default 70
        if (acceptable != null && acceptableWithWarnings != null
                && acceptableWithWarnings.compareTo(acceptable) >= 0) {
            errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds: acceptableWithWarnings ("
                    + acceptableWithWarnings.toPlainString() + ") must be below acceptable ("
                    + acceptable.toPlainString() + "), after defaults of "
                    + NumericScoreAggregator.DEFAULT_ACCEPTABLE + " / "
                    + NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS + " are filled in");
        }
    }

    /** The threshold given, the default when none is, or null when the one given is refused. */
    private BigDecimal thresholdOrDefault(JsonNode thresholds, String key, int min, BigDecimal defaultValue,
                                          List<String> errors) {
        JsonNode given = thresholds.get(key);
        return isGiven(given) ? threshold(given, "scoringPolicy.thresholds." + key, min, errors) : defaultValue;
    }

    private void validateWarningCredit(JsonNode warningCredit, List<String> errors) {
        if (!isGiven(warningCredit)) {
            return;
        }
        BigDecimal credit = finiteNumber(warningCredit);
        if (credit == null
                || credit.compareTo(WARNING_CREDIT_MIN) < 0
                || credit.compareTo(WARNING_CREDIT_MAX) > 0
                || credit.stripTrailingZeros().scale() > WARNING_CREDIT_MAX_DECIMALS) {
            errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.warningCredit: must be a number from "
                    + WARNING_CREDIT_MIN + " to " + WARNING_CREDIT_MAX + " with at most "
                    + WARNING_CREDIT_MAX_DECIMALS + " decimal (got " + shown(warningCredit) + ")");
        }
    }

    private BigDecimal threshold(JsonNode node, String path, int min, List<String> errors) {
        // a whole number: 90 and 90.0 are taken, 90.5 is not
        BigDecimal value = finiteNumber(node);
        if (value == null || !isWholeNumberFrom(value, min, THRESHOLD_MAX)) {
            errors.add(NUMERIC_VALUE_INVALID + ": " + path + ": must be a whole number from " + min + " to "
                    + THRESHOLD_MAX + " (got " + shown(node) + ")");
            return null;
        }
        return value;
    }

    private static boolean isGiven(JsonNode node) {
        return node != null && !node.isNull();
    }

    /** The number, or null when it is not one. 1e999 is read as an infinite double, which has no decimal value. */
    private static BigDecimal finiteNumber(JsonNode node) {
        if (!node.isNumber() || ((node.isDouble() || node.isFloat()) && !Double.isFinite(node.doubleValue()))) {
            return null;
        }
        return node.decimalValue();
    }

    private static String plain(BigDecimal value) {
        return Math.abs((long) value.scale()) > MAX_PLAIN_SCALE ? value.toString() : value.toPlainString();
    }

    private static boolean isWholeNumberFrom(BigDecimal value, int min, int max) {
        return isWholeNumber(value)
                && value.compareTo(BigDecimal.valueOf(min)) >= 0
                && value.compareTo(BigDecimal.valueOf(max)) <= 0;
    }

    private static boolean isWholeNumber(BigDecimal value) {
        return value.signum() == 0 || value.stripTrailingZeros().scale() <= 0;
    }
}
