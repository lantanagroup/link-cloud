package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.utils.Sha256;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricListColumn;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.RubricSettingsDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.services.scoring.NumericScoreAggregator;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.stereotype.Service;

import java.math.BigDecimal;
import java.util.Arrays;
import java.util.List;
import java.util.function.Function;

/**
 * Describes how this service treats rubrics, for a client that builds a definition: the limits and the
 * values the validators enforce, read from the validators themselves so the two cannot drift apart, and
 * the settings that change what publishing and retiring do.
 */
@Service
public class RubricSettingsService {

    private final RubricDefinitionValidator definitionValidator;
    private final ApplicableContextValidator applicableContextValidator;
    private final RubricDryRunConfig dryRunConfig;
    private final int maxPayloadBytes;
    private final long testChecksMaxPayloadBytes;
    private final String pipelineRubricId;
    private final boolean pipelineEnabled;
    private final boolean pipelineShadowEnabled;

    public RubricSettingsService(RubricDefinitionValidator definitionValidator,
                                 ApplicableContextValidator applicableContextValidator,
                                 RubricDryRunConfig dryRunConfig,
                                 @Value("${link.rubric.max-payload-bytes:262144}") int maxPayloadBytes,
                                 @Value("${link.rubric.sample-max-bytes:" + RubricSampleService.DEFAULT_MAX_BYTES + "}")
                                 long testChecksMaxPayloadBytes,
                                 @Value("${vaas.bridge.rubric-id:measure-report-submission-v1}") String pipelineRubricId,
                                 @Value("${vaas.bridge.enabled:false}") boolean pipelineEnabled,
                                 @Value("${vaas.bridge.shadow-enabled:false}") boolean pipelineShadowEnabled) {
        this.definitionValidator = definitionValidator;
        this.applicableContextValidator = applicableContextValidator;
        this.dryRunConfig = dryRunConfig;
        this.maxPayloadBytes = maxPayloadBytes;
        this.testChecksMaxPayloadBytes = testChecksMaxPayloadBytes;
        this.pipelineRubricId = pipelineRubricId;
        this.pipelineEnabled = pipelineEnabled;
        this.pipelineShadowEnabled = pipelineShadowEnabled;
    }

    // every value in the settings is fixed when the service starts, so they and their ETag are built once
    private static final ObjectMapper ETAG_MAPPER = new ObjectMapper();
    private volatile Snapshot snapshot;

    /**
     * The settings and their ETag: the quoted SHA-256 of the settings alone, so it moves only when a setting does.
     *
     * @param etag a strong entity tag, quotes included
     */
    public record Snapshot(RubricSettingsDto settings, String etag) {
        public static Snapshot of(RubricSettingsDto settings) {
            try {
                return new Snapshot(settings, "\"" + Sha256.hex(ETAG_MAPPER.writeValueAsString(settings)) + "\"");
            } catch (JsonProcessingException e) {
                throw new IllegalStateException("Could not write the rubric settings as JSON", e);
            }
        }
    }

    /** {@link #getSettings()} with its ETag, built on the first call and reused after. */
    public Snapshot snapshot() {
        Snapshot current = snapshot;
        if (current == null) {
            // two first calls at once both build it; the result is the same, so either may win
            current = Snapshot.of(getSettings());
            snapshot = current;
        }
        return current;
    }

    public RubricSettingsDto getSettings() {
        return RubricSettingsDto.builder()
                .dryRunRequiredForPublish(dryRunConfig.isRequiredForPublish())
                .pipelineRubricId(pipelineRubricId)
                .pipelineEnabled(pipelineEnabled)
                .pipelineShadowEnabled(pipelineShadowEnabled)
                .maxChecks(definitionValidator.getMaxChecks())
                .maxPayloadBytes(maxPayloadBytes)
                .testChecksMaxPayloadBytes(testChecksMaxPayloadBytes)
                .maxProfiles(RubricDefinitionValidator.MAX_PROFILES)
                .maxCombinatorChecks(RubricDefinitionValidator.MAX_COMBINATOR_CHECKS)
                .maxCombinatorDepth(RubricDefinitionValidator.MAX_COMBINATOR_DEPTH)
                .maxApplicableContextEntries(ApplicableContextValidator.MAX_ENTRIES)
                .idMinLength(RubricVersionPayloadDto.ID_MIN_LENGTH)
                .idMaxLength(RubricVersionPayloadDto.ID_MAX_LENGTH)
                .descriptionMaxLength(RubricVersionPayloadDto.DESCRIPTION_MAX_LENGTH)
                .ownerMaxLength(RubricVersionPayloadDto.OWNER_MAX_LENGTH)
                .semverMaxLength(RubricVersionPayloadDto.SEMVER_MAX_LENGTH)
                .codeMaxLength(RubricDefinitionValidator.MAX_CODE_LENGTH)
                .checkTextMaxLength(RubricDefinitionValidator.MAX_TEXT_PARAMETER_LENGTH)
                .regexMaxLength(RubricDefinitionValidator.MAX_WHITELIST_REGEX_LENGTH)
                .workflowTagMaxLength(ApplicableContextValidator.MAX_WORKFLOW_TAG_LENGTH)
                .checkTypes(Arrays.stream(CheckType.values()).map(this::describe).toList())
                .dimensions(List.of(PiqiDimension.values()))
                .dimensionDetails(Arrays.stream(PiqiDimension.values())
                        .map(d -> new RubricSettingsDto.DimensionSetting(d, d.getLabel(), d.getDescription()))
                        .toList())
                .severities(List.of(Severity.values()))
                .scoringPolicies(Arrays.stream(ScoringPolicyType.values())
                        .map(type -> new RubricSettingsDto.ScoringPolicySetting(
                                type.getValue(), type.isRollupRequired(), type.isNumeric()))
                        .toList())
                .rollups(RollupStrategy.allowedValues())
                .rollupDetails(Arrays.stream(RollupStrategy.values())
                        .map(r -> new RubricSettingsDto.RollupSetting(r.getValue(), r.getLabel(), r.getDescription()))
                        .toList())
                .severityDetails(labelled(Severity.values(), Severity::getLabel))
                .versionStatuses(labelled(RubricVersionStatus.values(), RubricVersionStatus::getLabel))
                .dryRunResults(labelled(RubricResultStatus.values(), RubricResultStatus::getLabel))
                .numericScoringDefaults(new RubricSettingsDto.NumericScoringDefaults(
                        NumericScoreAggregator.DEFAULT_ACCEPTABLE,
                        NumericScoreAggregator.DEFAULT_ACCEPTABLE_WITH_WARNINGS,
                        NumericScoreAggregator.DEFAULT_WARNING_CREDIT,
                        NumericScoreAggregator.DEFAULT_WEIGHT))
                .numericRanges(new RubricSettingsDto.NumericRanges(
                        wholeNumbers(ScoringPolicyValidator.ACCEPTABLE_MIN, ScoringPolicyValidator.THRESHOLD_MAX),
                        wholeNumbers(ScoringPolicyValidator.ACCEPTABLE_WITH_WARNINGS_MIN,
                                ScoringPolicyValidator.THRESHOLD_MAX),
                        new RubricSettingsDto.NumericRange(ScoringPolicyValidator.WARNING_CREDIT_MIN,
                                ScoringPolicyValidator.WARNING_CREDIT_MAX, false,
                                ScoringPolicyValidator.WARNING_CREDIT_MAX_DECIMALS),
                        wholeNumbers(ScoringPolicyValidator.WEIGHT_MIN, ScoringPolicyValidator.WEIGHT_MAX)))
                .matchModes(RubricDefinitionValidator.COMBINATOR_MATCH_MODES.stream().sorted().toList())
                .fhirResourceTypes(applicableContextValidator.getFhirResourceTypes().stream().sorted().toList())
                .rubricListColumns(Arrays.stream(RubricListColumn.values())
                        .map(c -> new RubricSettingsDto.ListColumnSetting(c.getFieldName(), c.getLabel(),
                                c.isFilterable(), c.isSortable(), c.isOptional(), c.isDefaultSelected()))
                        .toList())
                .build();
    }

    // each value of an enum with the name a person sees for it, in the enum's order
    private static <E extends Enum<E>> List<RubricSettingsDto.LabelSetting> labelled(E[] values,
                                                                                     Function<E, String> label) {
        return Arrays.stream(values).map(v -> new RubricSettingsDto.LabelSetting(v.name(), label.apply(v))).toList();
    }

    private static RubricSettingsDto.NumericRange wholeNumbers(int min, int max) {
        return new RubricSettingsDto.NumericRange(BigDecimal.valueOf(min), BigDecimal.valueOf(max), true, null);
    }

    private RubricSettingsDto.CheckTypeSetting describe(CheckType type) {
        // CUSTOM is not offered to clients for now. Only this flag says so: saving a rubric, the dry run and
        // $test-checks still accept and run a CUSTOM check that names a loaded plug-in.
        boolean supported = type != CheckType.CUSTOM;
        return new RubricSettingsDto.CheckTypeSetting(
                type,
                RubricDefinitionValidator.requiredDimension(type),
                RubricDefinitionValidator.allowedParameterKeys(type).stream().sorted().toList(),
                supported,
                type.getLabel(),
                type.getDescription());
    }
}
