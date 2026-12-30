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
 * The numeric types ({@code piqi-check-score}, {@code piqi-dimension-score}) don't take a {@code rollup}. They accept optional
 * {@code thresholds} and {@code warningCredit}, and their checks an optional {@code weight}; those fields are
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
                if (scoringPolicy.hasNonNull(key)) {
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
                            + WEIGHT_MIN + " to " + WEIGHT_MAX + " (got " + shown(plain(weight)) + ")");
                }
            }
            rejectChildWeights(check.getParameters(), "checks[" + label + "]", errors, 0);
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

        BigDecimal acceptable = NumericScoreAggregator.DEFAULT_ACCEPTABLE;
        BigDecimal acceptableWithWarnings = NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS;
        boolean thresholdsValid = true;
        JsonNode thresholds = scoringPolicy.get("thresholds");
        if (isGiven(thresholds)) {
            if (!thresholds.isObject()) {
                errors.add(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds: must be an object");
                thresholdsValid = false;
            } else {
                thresholds.fieldNames().forEachRemaining(key -> {
                    if (!THRESHOLD_KEYS.contains(key)) {
                        errors.add("scoringPolicy.thresholds: unknown property '" + shown(key) + "'");
                    }
                });
                BigDecimal a = threshold(thresholds.get("acceptable"), "scoringPolicy.thresholds.acceptable",
                        ACCEPTABLE_MIN, errors);
                BigDecimal w = threshold(thresholds.get("acceptableWithWarnings"),
                        "scoringPolicy.thresholds.acceptableWithWarnings", ACCEPTABLE_WITH_WARNINGS_MIN, errors);
                thresholdsValid = (a != null || !thresholds.hasNonNull("acceptable"))
                        && (w != null || !thresholds.hasNonNull("acceptableWithWarnings"));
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
        if (isGiven(warningCredit)) {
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
    }

    private BigDecimal threshold(JsonNode node, String path, int min, List<String> errors) {
        if (!isGiven(node)) {
            return null;
        }
        // a whole number: 90 and 90.0 are taken, 90.5 is not
        BigDecimal value = finiteNumber(node);
        if (value == null || !isWholeNumber(value) || value.compareTo(BigDecimal.valueOf(min)) < 0
                || value.compareTo(BigDecimal.valueOf(THRESHOLD_MAX)) > 0) {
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

    private static boolean isWholeNumber(BigDecimal value) {
        return value.signum() == 0 || value.stripTrailingZeros().scale() <= 0;
    }
}
