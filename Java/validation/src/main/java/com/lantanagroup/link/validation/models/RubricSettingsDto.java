package com.lantanagroup.link.validation.models;

import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.fasterxml.jackson.annotation.JsonInclude;
import com.fasterxml.jackson.annotation.JsonProperty;
import lombok.Builder;
import lombok.Getter;

import java.math.BigDecimal;
import java.util.List;
import java.util.Map;

/**
 * What a client needs to know about how this service treats rubrics before it sends one: the limits,
 * the values it accepts, and the settings that change what an action does.
 */
@Getter
@Builder
public class RubricSettingsDto {
    // whether $publish is refused until a dry run has completed for the version's current definition
    private boolean dryRunRequiredForPublish;
    // the rubric the reporting pipeline evaluates against (vaas.bridge.rubric-id)
    private String pipelineRubricId;
    // whether the pipeline decides on the rubric engine's result (vaas.bridge.enabled)
    private boolean pipelineEnabled;
    // whether the pipeline also runs the rubric engine alongside the engine that decides (vaas.bridge.shadow-enabled)
    private boolean pipelineShadowEnabled;

    private int maxChecks;
    private int maxPayloadBytes;
    // the largest $test-checks request, which can carry a FHIR resource to test against (link.rubric.sample-max-bytes)
    private long testChecksMaxPayloadBytes;
    private int maxProfiles;
    private int maxCombinatorChecks;
    private int maxCombinatorDepth;
    private int maxApplicableContextEntries;
    // the limits on a rubric's id, description and owner
    private int idMinLength;
    private int idMaxLength;
    private int descriptionMaxLength;
    private int ownerMaxLength;
    // the limits on a version's semver, a check's parameters.code, a terminology check's valueSetWhitelistRegex,
    // and each of applicableContext.workflowTags
    private int semverMaxLength;
    private int codeMaxLength;
    // the longest text in a check's parameters (the expression, failureMessage and so on); code and
    // valueSetWhitelistRegex have their own, shorter limits
    private int checkTextMaxLength;
    private int regexMaxLength;
    private int workflowTagMaxLength;

    private List<CheckTypeSetting> checkTypes;
    private List<PiqiDimension> dimensions;
    private List<DimensionSetting> dimensionDetails;
    private List<Severity> severities;
    private List<ScoringPolicySetting> scoringPolicies;
    private List<String> rollups;
    private List<RollupSetting> rollupDetails;
    private List<LabelSetting> severityDetails;
    // the statuses of a version, as the list filter and the summary cards name them
    private List<LabelSetting> versionStatuses;
    // the results a dry run can end with
    private List<LabelSetting> dryRunResults;
    // what a numeric rubric uses when it gives no thresholds, warningCredit or check weight
    private NumericScoringDefaults numericScoringDefaults;
    // the values a numeric rubric's thresholds, warningCredit and check weights may take
    private NumericRanges numericRanges;
    private List<String> matchModes;
    // the FHIR resource types applicableContext.fhirResources accepts
    private List<String> fhirResourceTypes;
    // the columns of the rubric list, in display order
    private List<ListColumnSetting> rubricListColumns;

    /**
     * @param type            the check type
     * @param dimension       the dimension a check of this type must use; null when it may use any the rubric declares
     * @param parameters      the parameter keys a check of this type accepts
     * @param supported       false for a type a client should not offer; for now that is CUSTOM
     * @param label           the name a person sees for the type
     * @param description     one sentence on what a check of the type does
     */
    public record CheckTypeSetting(CheckType type, PiqiDimension dimension, List<String> parameters, boolean supported,
                                   String label, String description) {
    }

    /**
     * @param code        the dimension
     * @param label       the name a person sees for it
     * @param description one sentence on what it measures
     */
    public record DimensionSetting(PiqiDimension code, String label, String description) {
    }

    /**
     * @param code        the rollup, as scoringPolicy.rollup gives it
     * @param label       the name a person sees for it
     * @param description one sentence on how it combines results
     */
    public record RollupSetting(String code, String label, String description) {
    }

    /**
     * @param code  the value, as the API sends and takes it
     * @param label the name a person sees for it
     */
    public record LabelSetting(String code, String label) {
    }

    /**
     * @param acceptable             scoringPolicy.thresholds.acceptable: a score at or above it is Acceptable
     * @param acceptableWithWarnings scoringPolicy.thresholds.acceptableWithWarnings: a score at or above it, and below
     *                               acceptable, is Acceptable with warnings
     * @param warningCredit          scoringPolicy.warningCredit: the share of its weight a check with only warnings earns
     * @param weight                 a check's weight
     */
    public record NumericScoringDefaults(BigDecimal acceptable, BigDecimal acceptableWithWarnings,
                                         BigDecimal warningCredit, int weight) {
    }

    /**
     * @param acceptable             scoringPolicy.thresholds.acceptable
     * @param acceptableWithWarnings scoringPolicy.thresholds.acceptableWithWarnings, which must also be below acceptable
     * @param warningCredit          scoringPolicy.warningCredit
     * @param weight                 a check's weight
     */
    public record NumericRanges(NumericRange acceptable, NumericRange acceptableWithWarnings,
                                NumericRange warningCredit, NumericRange weight) {
    }

    /**
     * @param min         the smallest value allowed
     * @param max         the largest value allowed
     * @param wholeNumber true when only whole numbers are allowed (90 and 90.0 are, 90.5 is not)
     * @param maxDecimals the most decimals allowed; left out for a whole number
     */
    @JsonInclude(JsonInclude.Include.NON_NULL)
    public record NumericRange(BigDecimal min, BigDecimal max, boolean wholeNumber, Integer maxDecimals) {
    }

    /**
     * @param name              the field the column shows, as the list response names it; for a sortable column also its sort field
     * @param label             the column heading
     * @param isFilterable      true when the search can filter on it
     * @param isSortable        true when the search can sort on it
     * @param isOptional        true when the user may hide it; false for a column that is always shown
     * @param isDefaultSelected true when the list shows it until the user chooses otherwise; always true for a
     *                          column that is not optional
     */
    public record ListColumnSetting(String name, String label,
                                    @JsonProperty("isFilterable") boolean isFilterable,
                                    @JsonProperty("isSortable") boolean isSortable,
                                    @JsonProperty("isOptional") boolean isOptional,
                                    @JsonProperty("isDefaultSelected") boolean isDefaultSelected) {
    }

    /**
     * @param type           the slug a definition gives as scoringPolicy.type
     * @param rollupRequired true when scoringPolicy.rollup must be given; false when it must be absent
     * @param isNumeric      true for a type that scores 0-100: thresholds, warningCredit and check weights are allowed
     *                       only with it
     */
    public record ScoringPolicySetting(String type, boolean rollupRequired,
                                       @JsonProperty("isNumeric") boolean isNumeric) {
    }
}
