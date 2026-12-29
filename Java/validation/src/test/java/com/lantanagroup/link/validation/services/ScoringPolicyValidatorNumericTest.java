package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.CheckDto;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;

import java.math.BigDecimal;
import java.util.ArrayList;
import java.util.List;

import static com.lantanagroup.link.validation.services.ScoringPolicyValidator.NUMERIC_FIELD_NOT_ALLOWED;
import static com.lantanagroup.link.validation.services.ScoringPolicyValidator.NUMERIC_VALUE_INVALID;
import static org.assertj.core.api.Assertions.assertThat;

/** Validation of the numeric scoring fields (thresholds, warningCredit, weight). */
class ScoringPolicyValidatorNumericTest {

    private static final ObjectMapper JSON = new ObjectMapper();

    private final ScoringPolicyValidator validator = new ScoringPolicyValidator();

    private static JsonNode json(String text) {
        try {
            return JSON.readTree(text);
        } catch (Exception e) {
            throw new RuntimeException(e);
        }
    }

    private List<String> validate(String policy) {
        List<String> errors = new ArrayList<>();
        validator.validate(json(policy), errors);
        return errors;
    }

    private List<String> validateWeights(String policy, CheckDto... checks) {
        List<String> errors = new ArrayList<>();
        validator.validateWeights(json(policy), List.of(checks), errors);
        return errors;
    }

    private static CheckDto check(String id, String weight) {
        return CheckDto.builder().id(id).type(CheckType.FHIRPATH).dimension(PiqiDimension.CONFORMANCE)
                .severityOverride(Severity.ERROR).weight(weight != null ? new BigDecimal(weight) : null).build();
    }

    @ParameterizedTest
    @ValueSource(strings = {"piqi-check-score", "piqi-dimension-score"})
    @DisplayName("each numeric type accepted with no other field (everything defaults)")
    void numericTypeAlone(String type) {
        assertThat(validate("{\"type\":\"" + type + "\"}")).isEmpty();
    }

    @Test
    @DisplayName("the full block with defaults spelled out is accepted")
    void fullBlock() {
        assertThat(validate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":90,\"acceptableWithWarnings\":70},\"warningCredit\":0.5}")).isEmpty();
        assertThat(validate("{\"type\":\"piqi-dimension-score\","
                + "\"thresholds\":{\"acceptable\":100,\"acceptableWithWarnings\":1},\"warningCredit\":0}")).isEmpty();
        assertThat(validate("{\"type\":\"piqi-dimension-score\",\"warningCredit\":1}")).isEmpty();
        assertThat(validate("{\"type\":\"piqi-dimension-score\",\"warningCredit\":0.2}")).isEmpty();
    }

    @Test
    @DisplayName("rollup is rejected on the numeric types")
    void rollupRejected() {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"rollup\":\"worst-of\"}"))
                .singleElement().asString().startsWith(NUMERIC_FIELD_NOT_ALLOWED).contains("scoringPolicy.rollup");
    }

    @ParameterizedTest
    @ValueSource(strings = {
            "{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\",\"warningCredit\":0.5}",
            "{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\",\"thresholds\":{\"acceptable\":90}}",
            "{\"type\":\"piqi-pass-fail\",\"thresholds\":{}}"})
    @DisplayName("thresholds and warningCredit are rejected on the other types")
    void numericFieldsOnOtherTypes(String policy) {
        assertThat(validate(policy)).singleElement().asString().startsWith(NUMERIC_FIELD_NOT_ALLOWED);
    }

    @Test
    @DisplayName("acceptable: 60 alone is rejected: the default acceptableWithWarnings is 70")
    void thresholdsCheckedAfterDefaults() {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":60}}"))
                .singleElement().asString().startsWith(NUMERIC_VALUE_INVALID).contains("must be below acceptable");
        // acceptableWithWarnings: 95 on its own is above the default acceptable of 90
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptableWithWarnings\":95}}"))
                .singleElement().asString().startsWith(NUMERIC_VALUE_INVALID);
    }

    @ParameterizedTest
    @ValueSource(strings = {
            "{\"acceptable\":80,\"acceptableWithWarnings\":80}",
            "{\"acceptable\":101}",
            "{\"acceptable\":90,\"acceptableWithWarnings\":-1}",
            "{\"acceptable\":\"90\"}",
            "{\"acceptable\":1e999}",
            "{\"acceptableWithWarnings\":-1e999}",
            "{\"acceptable\":90.5}",
            "{\"acceptable\":90,\"acceptableWithWarnings\":70.25}",
            "{\"acceptable\":true}"})
    @DisplayName("thresholds out of range, equal, with a fraction or not numbers are rejected")
    void badThresholds(String thresholds) {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":" + thresholds + "}"))
                .isNotEmpty()
                .allSatisfy(e -> assertThat(e).startsWith(NUMERIC_VALUE_INVALID));
    }

    @Test
    @DisplayName("a threshold is a whole number: 90.0 is taken as 90, 90.5 is refused and says so")
    void thresholdsAreWholeNumbers() {
        assertThat(validate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":90.0,\"acceptableWithWarnings\":70.00}}")).isEmpty();
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":90.5}}"))
                .singleElement().asString().isEqualTo(NUMERIC_VALUE_INVALID
                        + ": scoringPolicy.thresholds.acceptable: must be a whole number from 2 to 100 (got 90.5)");
    }

    @Test
    @DisplayName("acceptableWithWarnings starts at 1, so a score of 0 is never a pass; acceptable is above it, from 2")
    void lowestThresholds() {
        assertThat(validate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":2,\"acceptableWithWarnings\":1}}")).isEmpty();
        assertThat(validate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":90,\"acceptableWithWarnings\":0}}"))
                .containsExactly(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds.acceptableWithWarnings: "
                        + "must be a whole number from 1 to 100 (got 0)");
        // one message that says what to change, not also that the default 70 must be below it
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":0}}"))
                .containsExactly(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds.acceptable: "
                        + "must be a whole number from 2 to 100 (got 0)");
    }

    @ParameterizedTest
    @ValueSource(strings = {
            "{\"type\":\"piqi-check-score\",\"thresholds\":null,\"warningCredit\":null,\"rollup\":null}",
            "{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":null,\"acceptableWithWarnings\":null}}",
            "{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":80,\"acceptableWithWarnings\":null}}",
            "{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\",\"thresholds\":null,\"warningCredit\":null}"})
    @DisplayName("an optional field given as null counts as not given")
    void nullIsNotGiven(String policy) {
        assertThat(validate(policy)).isEmpty();
    }

    @Test
    @DisplayName("a null threshold takes its default, which the other is still compared with")
    void nullThresholdTakesDefault() {
        assertThat(validate("{\"type\":\"piqi-check-score\","
                + "\"thresholds\":{\"acceptable\":60,\"acceptableWithWarnings\":null}}"))
                .singleElement().asString().contains("acceptableWithWarnings (70) must be below acceptable (60)");
    }

    @Test
    @DisplayName("unknown keys are rejected, in the block and in thresholds")
    void unknownKeys() {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"excellent\":95}}"))
                .anyMatch(e -> e.contains("scoringPolicy.thresholds: unknown property 'excellent'"));
        assertThat(validate("{\"type\":\"piqi-check-score\",\"weights\":{}}"))
                .anyMatch(e -> e.contains("scoringPolicy: unknown property 'weights'"));
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":[90,70]}"))
                .anyMatch(e -> e.startsWith(NUMERIC_VALUE_INVALID));
    }

    @ParameterizedTest
    @ValueSource(strings = {"1.5", "-0.1", "0.55", "0.555", "\"0.5\"", "1e999"})
    @DisplayName("warningCredit outside 0..1, with more than 1 decimal, or not a number is rejected")
    void badWarningCredit(String credit) {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"warningCredit\":" + credit + "}"))
                .singleElement().asString().startsWith(NUMERIC_VALUE_INVALID).contains("warningCredit");
    }

    @Test
    @DisplayName("weights: whole numbers 1 to 100 are accepted on a numeric type, absent means 1")
    void goodWeights() {
        assertThat(validateWeights("{\"type\":\"piqi-check-score\"}",
                check("a", "1"), check("b", "100"), check("c", null), check("d", "2.0"))).isEmpty();
    }

    @ParameterizedTest
    @ValueSource(strings = {"0", "101", "2.5", "-3"})
    @DisplayName("weights: out of range or fractional are rejected")
    void badWeights(String weight) {
        assertThat(validateWeights("{\"type\":\"piqi-dimension-score\"}", check("a", weight)))
                .singleElement().asString().startsWith(NUMERIC_VALUE_INVALID).contains("checks[a].weight");
    }

    @Test
    @DisplayName("weights: a huge exponent is rejected in a short message, not written out in full")
    void hugeWeight() {
        assertThat(validateWeights("{\"type\":\"piqi-check-score\"}", check("a", "1e999999999")))
                .containsExactly(NUMERIC_VALUE_INVALID
                        + ": checks[a].weight: must be a whole number from 1 to 100 (got 1E+999999999)");
    }

    @Test
    @DisplayName("weights: a refused huge weight can still be returned in the definition; ordinary ones stay integers")
    void weightWrittenAsJson() {
        assertThat(JSON.valueToTree(check("a", "1e999999999")).get("weight").decimalValue())
                .isEqualByComparingTo("1e999999999");
        assertThat(JSON.valueToTree(check("a", "1e1")).get("weight").toString()).isEqualTo("10");
        assertThat(JSON.valueToTree(check("a", "100.0")).get("weight").toString()).isEqualTo("100");
    }

    @Test
    @DisplayName("weights: null on a combinator child counts as not given")
    void nullWeightOnCombinatorChild() {
        CheckDto combinator = CheckDto.builder().id("combo").type(CheckType.VALUESET)
                .parameters(json("{\"checks\":[{\"id\":\"x\",\"weight\":null}]}")).build();
        assertThat(validateWeights("{\"type\":\"piqi-check-score\"}", combinator)).isEmpty();
    }

    @Test
    @DisplayName("weights: rejected on the other policy types")
    void weightOnOtherType() {
        assertThat(validateWeights("{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\"}", check("a", "2")))
                .singleElement().asString().startsWith(NUMERIC_FIELD_NOT_ALLOWED).contains("checks[a].weight");
        // no weight is still fine
        assertThat(validateWeights("{\"type\":\"piqi-pass-fail\"}", check("a", null))).isEmpty();
    }

    @Test
    @DisplayName("weights: rejected on combinator child checks, at any depth")
    void weightOnCombinatorChild() {
        CheckDto combinator = CheckDto.builder().id("combo").type(CheckType.VALUESET)
                .dimension(PiqiDimension.TERMINOLOGY).severityOverride(Severity.ERROR).weight(new BigDecimal("3"))
                .parameters(json("{\"matchMode\":\"ANY\",\"checks\":["
                        + "{\"id\":\"x\",\"type\":\"VALUESET\",\"weight\":2,\"parameters\":{\"path\":\"a\",\"valueSet\":\"http://v\"}},"
                        + "{\"id\":\"y\",\"type\":\"VALUESET\",\"parameters\":{\"checks\":["
                        + "  {\"id\":\"z\",\"type\":\"VALUESET\",\"weight\":1,\"parameters\":{\"path\":\"a\",\"valueSet\":\"http://v\"}}]}}]}"))
                .build();
        List<String> errors = validateWeights("{\"type\":\"piqi-check-score\"}", combinator);
        assertThat(errors).hasSize(2).allSatisfy(e -> assertThat(e).startsWith(NUMERIC_FIELD_NOT_ALLOWED));
        assertThat(errors).anyMatch(e -> e.contains("checks[combo].parameters.checks[0].weight"));
        assertThat(errors).anyMatch(e -> e.contains("checks[combo].parameters.checks[1].parameters.checks[0].weight"));
    }

    @Test
    @DisplayName("weights: child checks are looked at only as deep as a combinator may be nested")
    void weightOnDeeplyNestedChild() {
        int levels = 300;
        String nested = "{\"checks\":[{\"weight\":1,\"parameters\":".repeat(levels) + "{}" + "}]}".repeat(levels);
        CheckDto combinator = CheckDto.builder().id("combo").type(CheckType.VALUESET).parameters(json(nested)).build();
        assertThat(validateWeights("{\"type\":\"piqi-check-score\"}", combinator))
                .hasSize(RubricDefinitionValidator.MAX_COMBINATOR_DEPTH)
                .allSatisfy(e -> assertThat(e).startsWith(NUMERIC_FIELD_NOT_ALLOWED).hasSizeLessThan(400));
    }

    @ParameterizedTest
    @ValueSource(strings = {"0", "0.1", "0.5", "0.50", "1", "1.0"})
    @DisplayName("warningCredit from 0 to 1 with at most 1 decimal is accepted")
    void creditWithOneDecimal(String credit) {
        assertThat(validate("{\"type\":\"piqi-check-score\",\"warningCredit\":" + credit + "}")).isEmpty();
    }

    @Test
    @DisplayName("an absurdly long value is shortened in the message, and the message around it stays whole")
    void longValues() {
        String zeros = "0".repeat(27);
        assertThat(validate("{\"type\":\"piqi-check-score\",\"warningCredit\":\"0.5" + "0".repeat(10_000) + "\"}"))
                .containsExactly(NUMERIC_VALUE_INVALID + ": scoringPolicy.warningCredit: must be a number from 0 to 1 "
                        + "with at most 1 decimal (got \"0.5" + "0".repeat(26) + "... [10005 characters])");
        assertThat(validate("{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":100" + "0".repeat(500) + "}}"))
                .containsExactly(NUMERIC_VALUE_INVALID + ": scoringPolicy.thresholds.acceptable: "
                        + "must be a whole number from 2 to 100 (got 100" + zeros + "... [503 characters])");
        assertThat(validateWeights("{\"type\":\"piqi-check-score\"}", check("a", "0.5" + "1".repeat(500))))
                .singleElement().asString().endsWith("(got 0.5" + "1".repeat(27) + "... [503 characters])");
    }
}
