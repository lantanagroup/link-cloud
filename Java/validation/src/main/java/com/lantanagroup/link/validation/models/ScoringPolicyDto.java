package com.lantanagroup.link.validation.models;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import lombok.AllArgsConstructor;
import lombok.Builder;
import lombok.Getter;
import lombok.NoArgsConstructor;
import lombok.Setter;
import lombok.extern.slf4j.Slf4j;

import java.math.BigDecimal;


@Getter
@Setter
@NoArgsConstructor
@AllArgsConstructor
@Builder
@Slf4j
public class ScoringPolicyDto {

    private ScoringPolicyType type;
    private RollupStrategy rollup;

    // numeric scoring only. null when the rubric doesn't set them, NumericScoreAggregator applies the
    // defaults (90 / 70 / 0.5)
    private BigDecimal acceptableThreshold;
    private BigDecimal acceptableWithWarningsThreshold;
    private BigDecimal warningCredit;

    /**
     * Parses a persisted scoring policy, preserving absent fields as null so that
     * {@code ScoringPolicyResolver} can apply its precedence (rubric, then configuration, then
     * WORST_OF). Defaulting at parse time would silently outrank the configuration fallback.
     * {@code ScoreAggregator}-side null handling keeps direct callers safe.
     */
    public static ScoringPolicyDto from(String scoringPolicyJson, ObjectMapper objectMapper) {
        if (scoringPolicyJson == null || scoringPolicyJson.isBlank()) {
            return ScoringPolicyDto.builder().build();
        }
        try {
            return from(objectMapper.readTree(scoringPolicyJson));
        } catch (Exception e) {
            log.warn("Failed to parse scoring policy '{}'; falling back to default: {}",
                    scoringPolicyJson, e.getMessage());
            return ScoringPolicyDto.builder().build();
        }
    }

    /**
     * A scoring policy given as JSON, as a rubric definition gives it; absent fields stay null, as in
     * {@link #from(String, ObjectMapper)}.
     */
    public static ScoringPolicyDto from(JsonNode node) {
        if (node == null || !node.isObject()) {
            return ScoringPolicyDto.builder().build();
        }
        return ScoringPolicyDto.builder()
                .type(ScoringPolicyType.fromValue(node.path("type").asText(null)).orElse(null))
                .rollup(RollupStrategy.fromValue(node.path("rollup").asText(null)).orElse(null))
                .acceptableThreshold(decimal(node.path("thresholds").get("acceptable")))
                .acceptableWithWarningsThreshold(decimal(node.path("thresholds").get("acceptableWithWarnings")))
                .warningCredit(decimal(node.get("warningCredit")))
                .build();
    }

    private static BigDecimal decimal(JsonNode node) {
        return node != null && node.isNumber() ? node.decimalValue() : null;
    }

    public static ScoringPolicyDto defaultPolicy() {
        return ScoringPolicyDto.builder()
                .type(ScoringPolicyType.PIQI_DIMENSION_SCORECARD)
                .rollup(RollupStrategy.WORST_OF)
                .build();
    }
}
