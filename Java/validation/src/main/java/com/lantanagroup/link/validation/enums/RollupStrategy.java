package com.lantanagroup.link.validation.enums;

import java.util.Arrays;
import java.util.List;
import java.util.Optional;

public enum RollupStrategy {
    WORST_OF("worst-of", "Worst of", "The overall result is the worst of the results it combines."),
    BEST_OF("best-of", "Best of", "The overall result is the best of the results it combines."),
    PASS_FAIL("pass-fail", "Pass/fail", "The overall result is Acceptable or Unacceptable only: Unacceptable when "
            + "any result is Unacceptable, otherwise Acceptable."),
    MAJORITY("majority", "Majority", "The overall result is the result that occurs most often; a tie goes to the "
            + "worse result."),
    ALL_MUST_PASS("all-must-pass", "All must pass", "The overall result is the worst of the results it combines.");

    private final String value;
    private final String label;
    private final String description;

    RollupStrategy(String value, String label, String description) {
        this.value = value;
        this.label = label;
        this.description = description;
    }

    /** The name a person sees for this rollup. */
    public String getLabel() {
        return label;
    }

    /** One sentence on how this rollup combines results. */
    public String getDescription() {
        return description;
    }

    public String getValue() {
        return value;
    }

    public static Optional<RollupStrategy> fromValue(String value) {
        return Arrays.stream(values()).filter(r -> r.value.equals(value)).findFirst();
    }

    public static List<String> allowedValues() {
        return Arrays.stream(values()).map(RollupStrategy::getValue).toList();
    }
}
