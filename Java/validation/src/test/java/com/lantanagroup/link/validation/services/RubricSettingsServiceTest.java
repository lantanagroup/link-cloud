package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.RubricDryRunConfig;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricListColumn;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.RubricSettingsDto;
import com.lantanagroup.link.validation.models.RubricSettingsDto.CheckTypeSetting;
import com.lantanagroup.link.validation.models.RubricSettingsDto.DimensionSetting;
import com.lantanagroup.link.validation.models.RubricSettingsDto.ListColumnSetting;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.models.RubricSettingsDto.ScoringPolicySetting;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;

import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;

class RubricSettingsServiceTest {

    private final RubricDefinitionValidator definitionValidator = mock(RubricDefinitionValidator.class);
    private final RubricDryRunConfig dryRunConfig = new RubricDryRunConfig();

    private RubricSettingsDto settings() {
        when(definitionValidator.getMaxChecks()).thenReturn(150);
        return new RubricSettingsService(definitionValidator, new ApplicableContextValidator(FhirContext.forR4Cached()),
                dryRunConfig, 4096, 8192, "bare-minimum-requirements", true, false).getSettings();
    }

    private static CheckTypeSetting type(RubricSettingsDto settings, CheckType type) {
        return settings.getCheckTypes().stream().filter(t -> t.type() == type).findFirst().orElseThrow();
    }

    @Test
    @DisplayName("the snapshot is built once: the same settings and ETag on every call, a quoted SHA-256")
    void snapshotIsBuiltOnce() {
        when(definitionValidator.getMaxChecks()).thenReturn(150);
        RubricSettingsService service = new RubricSettingsService(definitionValidator,
                new ApplicableContextValidator(FhirContext.forR4Cached()), dryRunConfig, 4096, 8192,
                "bare-minimum-requirements", true, false);

        RubricSettingsService.Snapshot first = service.snapshot();
        RubricSettingsService.Snapshot second = service.snapshot();

        assertThat(second).isSameAs(first);
        assertThat(first.etag()).matches("\"[0-9a-f]{64}\"");
        assertThat(first.settings().getMaxChecks()).isEqualTo(150);
        org.mockito.Mockito.verify(definitionValidator, org.mockito.Mockito.times(1)).getMaxChecks();
    }

    @Test
    @DisplayName("carries the configured limits and pipeline settings")
    void configuredValues() {
        dryRunConfig.setRequiredForPublish(true);

        RubricSettingsDto settings = settings();

        assertThat(settings.isDryRunRequiredForPublish()).isTrue();
        assertThat(settings.getPipelineRubricId()).isEqualTo("bare-minimum-requirements");
        assertThat(settings.isPipelineEnabled()).isTrue();
        assertThat(settings.isPipelineShadowEnabled()).isFalse();
        assertThat(settings.getMaxChecks()).isEqualTo(150);
        assertThat(settings.getMaxPayloadBytes()).isEqualTo(4096);
        assertThat(settings.getTestChecksMaxPayloadBytes()).isEqualTo(8192);
    }

    @Test
    @DisplayName("the limits are the validators' own")
    void validatorLimits() {
        RubricSettingsDto settings = settings();

        assertThat(settings.getMaxProfiles()).isEqualTo(RubricDefinitionValidator.MAX_PROFILES);
        assertThat(settings.getMaxCombinatorChecks()).isEqualTo(RubricDefinitionValidator.MAX_COMBINATOR_CHECKS);
        assertThat(settings.getMaxCombinatorDepth()).isEqualTo(RubricDefinitionValidator.MAX_COMBINATOR_DEPTH);
        assertThat(settings.getMaxApplicableContextEntries()).isEqualTo(ApplicableContextValidator.MAX_ENTRIES);
        assertThat(settings.getMatchModes()).containsExactly("ALL", "ANY");
    }

    @Test
    @DisplayName("every check type is described, with the dimension it is pinned to and the parameters it accepts")
    void checkTypes() {
        RubricSettingsDto settings = settings();

        assertThat(settings.getCheckTypes()).extracting(CheckTypeSetting::type).containsExactly(CheckType.values());
        assertThat(type(settings, CheckType.VALUESET).dimension()).isEqualTo(PiqiDimension.TERMINOLOGY);
        assertThat(type(settings, CheckType.VALUESET).parameters())
                .containsExactly("checks", "code", "failureMessage", "matchMode", "path", "system", "valueSet");
        assertThat(type(settings, CheckType.COMPLETENESS).dimension()).isEqualTo(PiqiDimension.COMPLETENESS);
        // FHIRPATH may use any dimension the rubric declares
        assertThat(type(settings, CheckType.FHIRPATH).dimension()).isNull();
        assertThat(type(settings, CheckType.FHIRPATH).parameters()).containsExactly("code", "expression", "failureMessage");
        assertThat(type(settings, CheckType.FHIR_CONFORMANCE).parameters()).containsExactly("profiles");
    }

    @Test
    @DisplayName("every check type carries a label and a description")
    void checkTypeText() {
        for (CheckTypeSetting setting : settings().getCheckTypes()) {
            assertThat(setting.label()).as(setting.type() + " label").isNotBlank().isEqualTo(setting.type().getLabel());
            assertThat(setting.description()).as(setting.type() + " description").isNotBlank()
                    .isEqualTo(setting.type().getDescription());
        }
        assertThat(type(settings(), CheckType.FHIRPATH).label()).isEqualTo("FHIRPath");
        assertThat(type(settings(), CheckType.VALUESET).label()).isEqualTo("Value set");
    }

    @Test
    @DisplayName("each dimension is described by a code, a label and a description, in the order of the dimensions list")
    void dimensionDetails() {
        RubricSettingsDto settings = settings();

        assertThat(settings.getDimensionDetails()).extracting(DimensionSetting::code).containsExactly(PiqiDimension.values());
        assertThat(settings.getDimensionDetails()).extracting(DimensionSetting::code).isEqualTo(settings.getDimensions());
        for (DimensionSetting detail : settings.getDimensionDetails()) {
            assertThat(detail.label()).as(detail.code() + " label").isNotBlank().isEqualTo(detail.code().getLabel());
            assertThat(detail.description()).as(detail.code() + " description").isNotBlank();
        }
    }

    @Test
    @DisplayName("the limits on a rubric's id, title and owner are the ones a save enforces")
    void fieldLimits() {
        RubricSettingsDto settings = settings();

        assertThat(settings.getIdMinLength()).isEqualTo(3);
        assertThat(settings.getIdMaxLength()).isEqualTo(128);
        assertThat(settings.getDescriptionMaxLength()).isEqualTo(600);
        assertThat(settings.getOwnerMaxLength()).isEqualTo(128);

        var validator = jakarta.validation.Validation.buildDefaultValidatorFactory().getValidator();
        assertThat(violations(validator, "a".repeat(settings.getIdMinLength()), "t", "o")).isEmpty();
        assertThat(violations(validator, "a".repeat(settings.getIdMinLength() - 1), "t", "o")).containsExactly("id");
        assertThat(violations(validator, "a".repeat(settings.getIdMaxLength()), "t", "o")).isEmpty();
        assertThat(violations(validator, "a".repeat(settings.getIdMaxLength() + 1), "t", "o")).containsExactly("id");
        assertThat(violations(validator, "abc", "t".repeat(settings.getDescriptionMaxLength()), "o")).isEmpty();
        assertThat(violations(validator, "abc", "t".repeat(settings.getDescriptionMaxLength() + 1), "o")).containsExactly("description");
        assertThat(violations(validator, "abc", "t", "o".repeat(settings.getOwnerMaxLength()))).isEmpty();
        assertThat(violations(validator, "abc", "t", "o".repeat(settings.getOwnerMaxLength() + 1))).containsExactly("owner");
    }

    // the names of the id, title and owner properties a save would refuse
    private static List<String> violations(jakarta.validation.Validator validator, String id, String title, String owner) {
        RubricVersionPayloadDto payload = RubricVersionPayloadDto.builder().id(id).semver("1.0.0").description(title)
                .owner(owner).dimensions(List.of(PiqiDimension.CONFORMANCE)).checks(List.of()).build();
        return validator.validate(payload).stream().map(v -> v.getPropertyPath().toString())
                .filter(p -> p.equals("id") || p.equals("description") || p.equals("owner")).distinct().sorted().toList();
    }

    @Test
    @DisplayName("the rubric list's columns, in display order, with what each can do")
    void rubricListColumns() {
        List<ListColumnSetting> columns = settings().getRubricListColumns();

        assertThat(columns).containsExactly(
                new ListColumnSetting("rubricId", "Rubric", false, true, false, true),
                new ListColumnSetting("dimensions", "Dimensions", true, false, true, true),
                new ListColumnSetting("updatedAt", "Updated on", false, true, true, true),
                new ListColumnSetting("status", "Status", true, false, true, true),
                new ListColumnSetting("rubricOwner", "Owner", true, false, true, false),
                new ListColumnSetting("createdAt", "Created on", false, false, true, false),
                new ListColumnSetting("actions", "Actions", false, false, false, true));
        assertThat(columns).hasSameSizeAs(RubricListColumn.values());
    }

    @Test
    @DisplayName("the limits on semver, code, whitelist regex and workflow tag are the validators' own")
    void moreFieldLimits() {
        RubricSettingsDto s = settings();
        assertThat(s.getSemverMaxLength()).isEqualTo(32).isEqualTo(RubricVersionPayloadDto.SEMVER_MAX_LENGTH);
        assertThat(s.getCodeMaxLength()).isEqualTo(128).isEqualTo(RubricDefinitionValidator.MAX_CODE_LENGTH);
        assertThat(s.getCheckTextMaxLength()).isEqualTo(4000)
                .isEqualTo(RubricDefinitionValidator.MAX_TEXT_PARAMETER_LENGTH);
        assertThat(s.getRegexMaxLength()).isEqualTo(512).isEqualTo(RubricDefinitionValidator.MAX_WHITELIST_REGEX_LENGTH);
        assertThat(s.getWorkflowTagMaxLength()).isEqualTo(128)
                .isEqualTo(ApplicableContextValidator.MAX_WORKFLOW_TAG_LENGTH);
    }

    @Test
    @DisplayName("rollups, severities, version statuses and dry-run results come with the text a person sees")
    void labels() {
        RubricSettingsDto s = settings();
        assertThat(s.getRollupDetails()).extracting(RubricSettingsDto.RollupSetting::code)
                .containsExactlyElementsOf(s.getRollups());
        assertThat(s.getRollupDetails()).extracting(RubricSettingsDto.RollupSetting::label)
                .containsExactly("Worst of", "Best of", "Pass/fail", "Majority", "All must pass");
        assertThat(s.getRollupDetails().get(4).description())
                .isEqualTo("The overall result is the worst of the results it combines.");
        assertThat(s.getRollupDetails()).allSatisfy(r -> assertThat(r.description()).isNotBlank());
        assertThat(s.getSeverityDetails()).containsExactly(new RubricSettingsDto.LabelSetting("ERROR", "Error"),
                new RubricSettingsDto.LabelSetting("WARNING", "Warning"),
                new RubricSettingsDto.LabelSetting("INFORMATION", "Information"));
        assertThat(s.getVersionStatuses()).containsExactly(new RubricSettingsDto.LabelSetting("DRAFT", "Draft"),
                new RubricSettingsDto.LabelSetting("PUBLISHED", "Published"),
                new RubricSettingsDto.LabelSetting("RETIRED", "Retired"));
        assertThat(s.getDryRunResults()).containsExactly(new RubricSettingsDto.LabelSetting("ACCEPTABLE", "Acceptable"),
                new RubricSettingsDto.LabelSetting("ACCEPTABLE_WITH_INFORMATION", "Acceptable with information"),
                new RubricSettingsDto.LabelSetting("ACCEPTABLE_WITH_WARNINGS", "Acceptable with warnings"),
                new RubricSettingsDto.LabelSetting("UNACCEPTABLE", "Unacceptable"),
                new RubricSettingsDto.LabelSetting("INCONCLUSIVE", "Inconclusive"));
        // the plain lists are still sent
        assertThat(s.getSeverities()).containsExactly(Severity.values());
    }

    @Test
    @DisplayName("numeric defaults and ranges are the ones scoring and validation use")
    void numericDefaultsAndRanges() throws Exception {
        // written as the response is, then read: a tree built straight from the object would show 100 as 1E+2
        ObjectMapper mapper = new ObjectMapper();
        var json = mapper.readTree(mapper.writeValueAsString(settings()));

        var defaults = json.get("numericScoringDefaults");
        assertThat(defaults.get("acceptable").decimalValue()).isEqualByComparingTo("90");
        assertThat(defaults.get("acceptableWithWarnings").decimalValue()).isEqualByComparingTo("70");
        assertThat(defaults.get("warningCredit").decimalValue()).isEqualByComparingTo("0.5");
        assertThat(defaults.get("weight").asInt()).isEqualTo(1);

        var ranges = json.get("numericRanges");
        assertThat(ranges.get("acceptable").toString()).isEqualTo("{\"min\":2,\"max\":100,\"wholeNumber\":true}");
        assertThat(ranges.get("acceptableWithWarnings").toString())
                .isEqualTo("{\"min\":1,\"max\":100,\"wholeNumber\":true}");
        assertThat(ranges.get("warningCredit").toString())
                .isEqualTo("{\"min\":0,\"max\":1,\"wholeNumber\":false,\"maxDecimals\":1}");
        assertThat(ranges.get("weight").toString()).isEqualTo("{\"min\":1,\"max\":100,\"wholeNumber\":true}");
    }

    @Test
    @DisplayName("the response, as JSON, has the fields the contract lists and no others")
    void jsonShape() throws Exception {
        var json = new ObjectMapper().valueToTree(settings());

        assertThat(json.fieldNames()).toIterable().containsExactlyInAnyOrder("dryRunRequiredForPublish",
                "pipelineRubricId", "pipelineEnabled", "pipelineShadowEnabled", "maxChecks", "maxPayloadBytes",
                "testChecksMaxPayloadBytes", "maxProfiles", "maxCombinatorChecks", "maxCombinatorDepth", "maxApplicableContextEntries",
                "idMinLength", "idMaxLength", "descriptionMaxLength", "ownerMaxLength", "semverMaxLength", "codeMaxLength", "checkTextMaxLength",
                "regexMaxLength", "workflowTagMaxLength", "checkTypes", "dimensions",
                "dimensionDetails", "severities", "scoringPolicies", "rollups", "rollupDetails", "severityDetails",
                "versionStatuses", "dryRunResults", "numericScoringDefaults", "numericRanges", "matchModes",
                "fhirResourceTypes", "rubricListColumns");
        assertThat(json.get("rollupDetails").get(0).fieldNames()).toIterable()
                .containsExactly("code", "label", "description");
        assertThat(json.get("severityDetails").get(0).fieldNames()).toIterable().containsExactly("code", "label");
        assertThat(json.get("numericScoringDefaults").fieldNames()).toIterable()
                .containsExactly("acceptable", "acceptableWithWarnings", "warningCredit", "weight");
        // a whole-number range has no maxDecimals
        assertThat(json.get("numericRanges").fieldNames()).toIterable()
                .containsExactly("acceptable", "acceptableWithWarnings", "warningCredit", "weight");
        assertThat(json.get("numericRanges").get("acceptable").fieldNames()).toIterable()
                .containsExactly("min", "max", "wholeNumber");
        assertThat(json.get("numericRanges").get("warningCredit").fieldNames()).toIterable()
                .containsExactly("min", "max", "wholeNumber", "maxDecimals");
        assertThat(json.get("checkTypes").get(0).fieldNames()).toIterable()
                .containsExactly("type", "dimension", "parameters", "supported", "label", "description");
        assertThat(json.get("dimensionDetails").get(0).fieldNames()).toIterable()
                .containsExactly("code", "label", "description");
        assertThat(json.get("rubricListColumns").get(0).fieldNames()).toIterable()
                .containsExactly("name", "label", "isFilterable", "isSortable", "isOptional", "isDefaultSelected");
        // a type that may use any dimension has none pinned: the field is there, null
        assertThat(json.get("checkTypes").get(2).get("type").asText()).isEqualTo("FHIRPATH");
        assertThat(json.get("checkTypes").get(2).get("dimension").isNull()).isTrue();
    }

    @Test
    @DisplayName("CUSTOM is not offered; every other type is supported")
    void customSupport() {
        RubricSettingsDto settings = settings();

        assertThat(type(settings, CheckType.CUSTOM).supported()).isFalse();
        assertThat(settings.getCheckTypes()).filteredOn(t -> t.type() != CheckType.CUSTOM).allMatch(CheckTypeSetting::supported);
    }

    @Test
    @DisplayName("scoring policies say whether a roll-up is required (the status scorecards) and whether they are "
            + "numeric (only the two score types)")
    void scoringPolicies() {
        RubricSettingsDto settings = settings();

        assertThat(settings.getScoringPolicies()).containsExactly(
                new ScoringPolicySetting("piqi-dimension-status", true, false),
                new ScoringPolicySetting("piqi-check-status", true, false),
                new ScoringPolicySetting("piqi-pass-fail", false, false),
                new ScoringPolicySetting("piqi-check-score", false, true),
                new ScoringPolicySetting("piqi-dimension-score", false, true));
        assertThat(settings.getRollups()).containsExactly("worst-of", "best-of", "pass-fail", "majority", "all-must-pass");
        assertThat(settings.getDimensions()).containsExactly(PiqiDimension.values());
        assertThat(settings.getSeverities()).containsExactly(Severity.values());
    }

    @Test
    @DisplayName("the FHIR resource types are the R4 ones the applicable context accepts, in order")
    void fhirResourceTypes() {
        List<String> types = settings().getFhirResourceTypes();

        assertThat(types).contains("Patient", "Observation", "DiagnosticReport").isSorted().doesNotHaveDuplicates();
        assertThat(types).doesNotContain("NotAResource");
    }
}
