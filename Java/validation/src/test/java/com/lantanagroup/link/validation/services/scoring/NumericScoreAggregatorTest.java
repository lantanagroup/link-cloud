package com.lantanagroup.link.validation.services.scoring;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.models.ScoreBreakdownEntryDto;
import com.lantanagroup.link.validation.models.ScoreCardDto;
import com.lantanagroup.link.validation.models.ScoringPolicyDto;
import com.lantanagroup.link.validation.services.ScoreAggregator;
import com.lantanagroup.link.validation.services.execution.CheckExecutionResult;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.EnumSource;

import java.math.BigDecimal;
import java.util.ArrayList;
import java.util.List;

import static com.lantanagroup.link.validation.enums.PiqiDimension.COMPLETENESS;
import static com.lantanagroup.link.validation.enums.PiqiDimension.CONFORMANCE;
import static com.lantanagroup.link.validation.enums.PiqiDimension.TERMINOLOGY;
import static com.lantanagroup.link.validation.enums.RubricResultStatus.ACCEPTABLE;
import static com.lantanagroup.link.validation.enums.RubricResultStatus.ACCEPTABLE_WITH_INFORMATION;
import static com.lantanagroup.link.validation.enums.RubricResultStatus.ACCEPTABLE_WITH_WARNINGS;
import static com.lantanagroup.link.validation.enums.RubricResultStatus.INCONCLUSIVE;
import static com.lantanagroup.link.validation.enums.RubricResultStatus.UNACCEPTABLE;
import static org.assertj.core.api.Assertions.assertThat;

/**
 * Numeric scoring through {@link ScoreAggregator#aggregate} for both numeric types: the A/B/C/D example,
 * thresholds, rounding, crashed checks and the JSON output.
 */
class NumericScoreAggregatorTest {

    private static final ObjectMapper JSON = new ObjectMapper();
    private static final ScoringPolicyType CHECK = ScoringPolicyType.PIQI_NUMERIC_CHECK_SCORECARD;
    private static final ScoringPolicyType DIMENSION = ScoringPolicyType.PIQI_NUMERIC_DIMENSION_SCORECARD;

    private final ScoreAggregator aggregator = new ScoreAggregator(new FindingStatusResolver());

    private static CheckExecutionResult check(String id, PiqiDimension dimension, int weight, RubricResultStatus status) {
        return CheckExecutionResult.builder().checkLocalId(id).dimension(dimension).weight(weight).status(status).build();
    }

    private static CheckExecutionResult crashed(String id, PiqiDimension dimension, int weight) {
        // the existing types still see a crashed check as UNACCEPTABLE, only numeric scoring reads executionError
        return CheckExecutionResult.builder().checkLocalId(id).dimension(dimension).weight(weight)
                .status(UNACCEPTABLE).executionError(true).build();
    }

    /** A (weight 2) passes, B warns, C is info only, D is inconclusive. */
    private static List<CheckExecutionResult> example() {
        return new ArrayList<>(List.of(
                check("A", CONFORMANCE, 2, ACCEPTABLE),
                check("B", TERMINOLOGY, 1, ACCEPTABLE_WITH_WARNINGS),
                check("C", CONFORMANCE, 1, ACCEPTABLE_WITH_INFORMATION),
                check("D", COMPLETENESS, 1, INCONCLUSIVE)));
    }

    private static ScoringPolicyDto policy(ScoringPolicyType type) {
        return ScoringPolicyDto.builder().type(type).build();
    }

    private ScoreCardDto score(List<CheckExecutionResult> checks, ScoringPolicyType type) {
        return aggregator.aggregate(checks, policy(type));
    }

    private static ScoreBreakdownEntryDto row(ScoreCardDto card, String checkId) {
        return card.getBreakdown().stream().filter(e -> checkId.equals(e.getCheckId())).findFirst().orElseThrow();
    }

    private static ScoreBreakdownEntryDto row(ScoreCardDto card, PiqiDimension dimension) {
        return card.getBreakdown().stream().filter(e -> dimension == e.getDimension()).findFirst().orElseThrow();
    }

    // ---- A/B/C/D example ----------------------------------------------------------------------------------------

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("A/B/C/D example: 3.5 / 4 = 87.50, ACCEPTABLE_WITH_WARNINGS, for both types")
    void example_scores8750(ScoringPolicyType type) {
        ScoreCardDto card = score(example(), type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("87.50");
        assertThat(card.getValueInPercentage().scale()).isEqualTo(2);
        assertThat(card.getTotalWeight()).isEqualTo(4);
        assertThat(card.getTotalEarnedWeight()).isEqualByComparingTo("3.5");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE_WITH_WARNINGS);
    }

    @Test
    @DisplayName("check type: byCheck as the check scorecard, breakdown sorted by loss, INCONCLUSIVE last")
    void example_checkBreakdown() {
        ScoreCardDto card = score(example(), CHECK);

        assertThat(card.getByDimension()).isNull();
        assertThat(card.getByCheck()).containsExactly(
                java.util.Map.entry("A", ACCEPTABLE),
                java.util.Map.entry("B", ACCEPTABLE_WITH_WARNINGS),
                java.util.Map.entry("C", ACCEPTABLE_WITH_INFORMATION),
                java.util.Map.entry("D", INCONCLUSIVE));
        assertThat(card.getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId).containsExactly("B", "A", "C", "D");
        assertThat(row(card, "A").getWeight()).isEqualTo(2);
        assertThat(row(card, "A").getEarnedWeight()).isEqualByComparingTo("2.0");
        assertThat(row(card, "B").getEarnedWeight()).isEqualByComparingTo("0.5");
        assertThat(row(card, "C").getEarnedWeight()).isEqualByComparingTo("1.0");
        // an INCONCLUSIVE check shows its weight but no earnedWeight
        assertThat(row(card, "D").getWeight()).isEqualTo(1);
        assertThat(row(card, "D").getEarnedWeight()).isNull();
        assertThat(row(card, "D").getStatus()).isEqualTo(INCONCLUSIVE);
    }

    @Test
    @DisplayName("dimension type: CONFORMANCE 3.0 of 3, TERMINOLOGY 0.5 of 1, COMPLETENESS not counted")
    void example_dimensionBreakdown() {
        ScoreCardDto card = score(example(), DIMENSION);

        assertThat(card.getByCheck()).isNull();
        assertThat(card.getByDimension())
                .containsEntry(CONFORMANCE, ACCEPTABLE_WITH_INFORMATION)
                // 0.5 of 1 is 50.00, below 70
                .containsEntry(TERMINOLOGY, UNACCEPTABLE)
                .containsEntry(COMPLETENESS, INCONCLUSIVE)
                .hasSize(3);
        assertThat(card.getBreakdown()).extracting(ScoreBreakdownEntryDto::getDimension)
                .containsExactly(TERMINOLOGY, CONFORMANCE, COMPLETENESS);
        assertThat(row(card, CONFORMANCE).getWeight()).isEqualTo(3);
        assertThat(row(card, CONFORMANCE).getEarnedWeight()).isEqualByComparingTo("3.0");
        assertThat(row(card, TERMINOLOGY).getWeight()).isEqualTo(1);
        assertThat(row(card, TERMINOLOGY).getEarnedWeight()).isEqualByComparingTo("0.5");
        // a dimension whose checks are all INCONCLUSIVE has neither weight nor earnedWeight
        assertThat(row(card, COMPLETENESS).getWeight()).isNull();
        assertThat(row(card, COMPLETENESS).getEarnedWeight()).isNull();
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("C UNACCEPTABLE: 2.5 / 4 = 62.50, UNACCEPTABLE")
    void cUnacceptable(ScoringPolicyType type) {
        List<CheckExecutionResult> checks = example();
        checks.set(2, check("C", CONFORMANCE, 1, UNACCEPTABLE));
        ScoreCardDto card = score(checks, type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("62.50");
        assertThat(card.getInterpretation()).isEqualTo(UNACCEPTABLE);
        if (type == DIMENSION) {
            // 2 of 3 is 66.67, below 70
            assertThat(card.getByDimension()).containsEntry(CONFORMANCE, UNACCEPTABLE);
            assertThat(row(card, CONFORMANCE).getWeight()).isEqualTo(3);
            assertThat(row(card, CONFORMANCE).getEarnedWeight()).isEqualByComparingTo("2.0");
            // CONFORMANCE lost 1.0, TERMINOLOGY 0.5: CONFORMANCE first
            assertThat(card.getBreakdown().get(0).getDimension()).isEqualTo(CONFORMANCE);
        } else {
            assertThat(card.getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId).containsExactly("C", "B", "A", "D");
        }
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("C crashed: left out like D, 2.5 / 3 = 83.33, ACCEPTABLE_WITH_WARNINGS")
    void cCrashed(ScoringPolicyType type) {
        List<CheckExecutionResult> checks = example();
        checks.set(2, crashed("C", CONFORMANCE, 1));
        ScoreCardDto card = score(checks, type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("83.33");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE_WITH_WARNINGS);
        if (type == DIMENSION) {
            assertThat(card.getByDimension()).containsEntry(CONFORMANCE, ACCEPTABLE);
            assertThat(row(card, CONFORMANCE).getWeight()).isEqualTo(2);
            assertThat(row(card, CONFORMANCE).getEarnedWeight()).isEqualByComparingTo("2.0");
        } else {
            assertThat(card.getByCheck()).containsEntry("C", INCONCLUSIVE);
            assertThat(row(card, "C").getStatus()).isEqualTo(INCONCLUSIVE);
            assertThat(row(card, "C").getEarnedWeight()).isNull();
            assertThat(card.getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId).containsExactly("B", "A", "C", "D");
        }
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("B ACCEPTABLE: 4 / 4 = 100.00, ACCEPTABLE_WITH_INFORMATION because of C; D being INCONCLUSIVE does not change that")
    void bAcceptable(ScoringPolicyType type) {
        List<CheckExecutionResult> checks = example();
        checks.set(1, check("B", TERMINOLOGY, 1, ACCEPTABLE));
        ScoreCardDto card = score(checks, type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("100.00");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE_WITH_INFORMATION);
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("an UNACCEPTABLE FHIR_CONFORMANCE check (weight 3) earns 0")
    void conformanceUnacceptable_earnsZero(ScoringPolicyType type) {
        // worst finding is an ERROR, so the check is already UNACCEPTABLE before scoring
        ScoreCardDto card = score(List.of(check("fhir", CONFORMANCE, 3, UNACCEPTABLE), check("ok", TERMINOLOGY, 1, ACCEPTABLE)), type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("25.00");
        assertThat(card.getInterpretation()).isEqualTo(UNACCEPTABLE);
        ScoreBreakdownEntryDto first = card.getBreakdown().get(0);
        assertThat(first.getEarnedWeight()).isEqualByComparingTo("0");
        assertThat(first.getWeight()).isEqualTo(3);
    }

    // ---- thresholds per dimension ------------------------------------------------------------------------------

    @Test
    @DisplayName("a dimension takes the thresholds on its own score: 99 of 100 is ACCEPTABLE despite one failed check")
    void dimensionUsesThresholds() {
        ScoreCardDto card = score(List.of(
                check("c1", CONFORMANCE, 99, ACCEPTABLE), check("c2", CONFORMANCE, 1, UNACCEPTABLE),
                check("t1", TERMINOLOGY, 8, ACCEPTABLE), check("t2", TERMINOLOGY, 2, UNACCEPTABLE),
                check("m1", COMPLETENESS, 5, ACCEPTABLE), check("m2", COMPLETENESS, 5, UNACCEPTABLE)), DIMENSION);
        assertThat(card.getByDimension())
                .containsEntry(CONFORMANCE, ACCEPTABLE)
                .containsEntry(TERMINOLOGY, ACCEPTABLE_WITH_WARNINGS)
                .containsEntry(COMPLETENESS, UNACCEPTABLE);
        assertThat(row(card, CONFORMANCE).getStatus()).isEqualTo(ACCEPTABLE);
        // the overall score is over all checks (112 of 120), not the average of 99, 80 and 50
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("93.33");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE);
    }

    @Test
    @DisplayName("a dimension uses the rubric's own thresholds")
    void dimensionUsesCustomThresholds() {
        ScoringPolicyDto policy = ScoringPolicyDto.builder().type(DIMENSION)
                .acceptableThreshold(new BigDecimal("60"))
                .acceptableWithWarningsThreshold(new BigDecimal("40"))
                .build();
        ScoreCardDto card = aggregator.aggregate(List.of(
                check("t1", TERMINOLOGY, 1, ACCEPTABLE), check("t2", TERMINOLOGY, 1, UNACCEPTABLE)), policy);
        assertThat(card.getByDimension()).containsEntry(TERMINOLOGY, ACCEPTABLE_WITH_WARNINGS);
    }

    // ---- status rules ------------------------------------------------------------------------------------------

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("every check INCONCLUSIVE or crashed: INCONCLUSIVE, no totals or percentage")
    void allInconclusive(ScoringPolicyType type) {
        ScoreCardDto card = score(List.of(check("x", CONFORMANCE, 2, INCONCLUSIVE), crashed("y", TERMINOLOGY, 1)), type);
        assertThat(card.getInterpretation()).isEqualTo(INCONCLUSIVE);
        assertThat(card.getTotalWeight()).isNull();
        assertThat(card.getTotalEarnedWeight()).isNull();
        assertThat(card.getValueInPercentage()).isNull();
        assertThat(card.getBreakdown()).allSatisfy(e -> assertThat(e.getEarnedWeight()).isNull());
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("no enabled checks: ACCEPTABLE, no value")
    void noChecks(ScoringPolicyType type) {
        ScoreCardDto card = score(List.of(), type);
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE);
        assertThat(card.getValueInPercentage()).isNull();
        assertThat(card.getBreakdown()).isEmpty();
    }

    @ParameterizedTest
    @EnumSource(value = ScoringPolicyType.class, names = {"PIQI_NUMERIC_CHECK_SCORECARD", "PIQI_NUMERIC_DIMENSION_SCORECARD"})
    @DisplayName("every check UNACCEPTABLE: value 0.00, distinct from no score")
    void allUnacceptable(ScoringPolicyType type) {
        ScoreCardDto card = score(List.of(check("x", CONFORMANCE, 2, UNACCEPTABLE)), type);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("0.00");
        assertThat(card.getInterpretation()).isEqualTo(UNACCEPTABLE);
    }

    @Test
    @DisplayName("boundaries: exactly 90.00 is ACCEPTABLE, exactly 70.00 is ACCEPTABLE_WITH_WARNINGS")
    void defaultThresholdBoundaries() {
        // 9 / 10
        ScoreCardDto ninety = score(List.of(check("a", CONFORMANCE, 9, ACCEPTABLE), check("b", CONFORMANCE, 1, UNACCEPTABLE)), CHECK);
        assertThat(ninety.getValueInPercentage()).isEqualByComparingTo("90.00");
        assertThat(ninety.getInterpretation()).isEqualTo(ACCEPTABLE);
        // 7 / 10
        ScoreCardDto seventy = score(List.of(check("a", CONFORMANCE, 7, ACCEPTABLE), check("b", CONFORMANCE, 3, UNACCEPTABLE)), CHECK);
        assertThat(seventy.getValueInPercentage()).isEqualByComparingTo("70.00");
        assertThat(seventy.getInterpretation()).isEqualTo(ACCEPTABLE_WITH_WARNINGS);
        // 69 / 100
        ScoreCardDto below = score(List.of(check("a", CONFORMANCE, 69, ACCEPTABLE), check("b", CONFORMANCE, 31, UNACCEPTABLE)), CHECK);
        assertThat(below.getInterpretation()).isEqualTo(UNACCEPTABLE);
    }

    @Test
    @DisplayName("thresholds compare the rounded score: 66.666... rounds HALF_UP to 66.67, which meets 66.67")
    void thresholdsUseRoundedScore() {
        ScoringPolicyDto policy = ScoringPolicyDto.builder().type(CHECK)
                .acceptableThreshold(new BigDecimal("66.67"))
                .acceptableWithWarningsThreshold(new BigDecimal("50"))
                .build();
        ScoreCardDto card = aggregator.aggregate(
                List.of(check("a", CONFORMANCE, 2, ACCEPTABLE), check("b", CONFORMANCE, 1, UNACCEPTABLE)), policy);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("66.67");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE);
    }

    @Test
    @DisplayName("custom warningCredit and thresholds: credit 0.25 gives 1.25 / 2 = 62.50, ACCEPTABLE at 60")
    void customWarningCreditAndThresholds() {
        ScoringPolicyDto policy = ScoringPolicyDto.builder().type(CHECK)
                .warningCredit(new BigDecimal("0.25"))
                .acceptableThreshold(new BigDecimal("60"))
                .acceptableWithWarningsThreshold(new BigDecimal("40"))
                .build();
        ScoreCardDto card = aggregator.aggregate(List.of(
                check("a", CONFORMANCE, 1, ACCEPTABLE), check("b", TERMINOLOGY, 1, ACCEPTABLE_WITH_WARNINGS)), policy);
        assertThat(card.getValueInPercentage()).isEqualByComparingTo("62.50");
        assertThat(card.getInterpretation()).isEqualTo(ACCEPTABLE);
        assertThat(row(card, "b").getEarnedWeight()).isEqualByComparingTo("0.25");
    }

    @Test
    @DisplayName("warningCredit 0: a warning counts as nothing; warningCredit 1: as ACCEPTABLE")
    void warningCreditExtremes() {
        List<CheckExecutionResult> checks = List.of(check("w", TERMINOLOGY, 1, ACCEPTABLE_WITH_WARNINGS));
        ScoreCardDto zero = aggregator.aggregate(checks,
                ScoringPolicyDto.builder().type(CHECK).warningCredit(BigDecimal.ZERO).build());
        assertThat(zero.getValueInPercentage()).isEqualByComparingTo("0.00");
        ScoreCardDto one = aggregator.aggregate(checks,
                ScoringPolicyDto.builder().type(CHECK).warningCredit(BigDecimal.ONE).build());
        assertThat(one.getValueInPercentage()).isEqualByComparingTo("100.00");
    }

    @Test
    @DisplayName("ties in loss are ordered by checkId")
    void tiesOrderedById() {
        ScoreCardDto card = score(List.of(
                check("z", CONFORMANCE, 1, UNACCEPTABLE),
                check("a", CONFORMANCE, 1, UNACCEPTABLE),
                check("m", CONFORMANCE, 5, ACCEPTABLE),
                check("big", CONFORMANCE, 2, UNACCEPTABLE)), CHECK);
        assertThat(card.getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId).containsExactly("big", "a", "z", "m");
    }

    @Test
    @DisplayName("the summed earned over summed weight in the breakdown rebuilds the score")
    void breakdownRebuildsScore() {
        for (ScoringPolicyType type : List.of(CHECK, DIMENSION)) {
            ScoreCardDto card = score(example(), type);
            BigDecimal earned = BigDecimal.ZERO;
            BigDecimal weight = BigDecimal.ZERO;
            for (ScoreBreakdownEntryDto e : card.getBreakdown()) {
                if (e.getEarnedWeight() != null) {
                    earned = earned.add(e.getEarnedWeight());
                    weight = weight.add(BigDecimal.valueOf(e.getWeight()));
                }
            }
            assertThat(earned.multiply(BigDecimal.valueOf(100)).divide(weight, 2, java.math.RoundingMode.HALF_UP))
                    .isEqualByComparingTo(card.getValueInPercentage());
        }
    }

    // ---- existing types are unchanged --------------------------------------------------------------------------

    @Test
    @DisplayName("piqi-check-status still counts a crashed check as UNACCEPTABLE")
    void crashRuleIsNumericOnly() {
        ScoreCardDto card = aggregator.aggregate(List.of(crashed("c", CONFORMANCE, 1)),
                ScoringPolicyDto.builder().type(ScoringPolicyType.PIQI_CHECK_SCORECARD).rollup(RollupStrategy.WORST_OF).build());
        assertThat(card.getInterpretation()).isEqualTo(UNACCEPTABLE);
        assertThat(card.getByCheck()).containsEntry("c", UNACCEPTABLE);
        assertThat(card.getValueInPercentage()).isNull();
        assertThat(card.getBreakdown()).isNull();
    }

    // ---- JSON shape --------------------------------------------------------------------------------------------

    @Test
    @DisplayName("serializes the totals and valueInPercentage, and leaves earnedWeight out of INCONCLUSIVE rows")
    void json_checkType() throws Exception {
        String text = JSON.writeValueAsString(score(example(), CHECK));
        assertThat(text).contains("\"totalWeight\":4,\"totalEarnedWeight\":3.5,\"valueInPercentage\":87.50");
        JsonNode json = JSON.readTree(text);
        JsonNode first = json.get("breakdown").get(0);
        assertThat(JSON.writeValueAsString(first))
                .isEqualTo("{\"checkId\":\"B\",\"weight\":1,\"status\":\"ACCEPTABLE_WITH_WARNINGS\",\"earnedWeight\":0.5}");
        assertThat(JSON.writeValueAsString(json.get("breakdown").get(1))).contains("\"earnedWeight\":2.0");
        assertThat(json.get("breakdown").get(3).has("earnedWeight")).isFalse();
        assertThat(json.has("byDimension")).isFalse();
    }

    @Test
    @DisplayName("dimension type: a fully INCONCLUSIVE dimension serializes with status only")
    void json_dimensionType() throws Exception {
        JsonNode json = JSON.valueToTree(score(example(), DIMENSION));
        assertThat(JSON.writeValueAsString(json.get("breakdown").get(2)))
                .isEqualTo("{\"dimension\":\"COMPLETENESS\",\"status\":\"INCONCLUSIVE\"}");
        assertThat(json.has("byCheck")).isFalse();
    }

    @Test
    @DisplayName("no score: the totals and percentage are absent from the JSON, not 0")
    void json_noValue() {
        JsonNode json = JSON.valueToTree(score(List.of(check("x", CONFORMANCE, 1, INCONCLUSIVE)), CHECK));
        assertThat(json.has("totalWeight")).isFalse();
        assertThat(json.has("totalEarnedWeight")).isFalse();
        assertThat(json.has("valueInPercentage")).isFalse();
        assertThat(json.get("interpretation").asText()).isEqualTo("INCONCLUSIVE");
    }

    @Test
    @DisplayName("valueInPercentage round-trips through score_json with its 2 decimals")
    void json_roundTrip() throws Exception {
        String stored = JSON.writeValueAsString(score(example(), DIMENSION));
        ScoreCardDto read = JSON.readValue(stored, ScoreCardDto.class);
        assertThat(read.getValueInPercentage()).isEqualTo(new BigDecimal("87.50"));
        assertThat(read.getBreakdown()).hasSize(3);
    }

    @Test
    @DisplayName("a score_json saved with the old names (value, earned) is still read")
    void json_readsOldNames() throws Exception {
        ScoreCardDto read = JSON.readValue("{\"interpretation\":\"ACCEPTABLE_WITH_WARNINGS\",\"value\":87.50,"
                + "\"breakdown\":[{\"checkId\":\"B\",\"weight\":1,\"earned\":0.5}]}", ScoreCardDto.class);
        assertThat(read.getValueInPercentage()).isEqualByComparingTo("87.50");
        assertThat(row(read, "B").getEarnedWeight()).isEqualByComparingTo("0.5");
    }
}
