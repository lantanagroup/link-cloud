package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.RubricVersionPayloadDto;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.CsvSource;
import org.junit.jupiter.params.provider.EnumSource;
import org.junit.jupiter.params.provider.ValueSource;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatCode;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.when;

/**
 * Unit coverage for the real {@link RubricDefinitionValidator} logic across a matrix of check-type
 * and data variations. These assert the intended semantic-validation behaviour directly (no HTTP
 * layer), so they document what the validator accepts and rejects.
 */
class RubricDefinitionValidatorTest {

    private static final ObjectMapper JSON = new ObjectMapper();
    private static final FhirContext FHIR_CONTEXT = FhirContext.forR4();
    private static final IFhirPath FHIR_PATH = FHIR_CONTEXT.newFhirPath();
    private static final int MAX_CHECKS = 200;

    private CustomCheckExecutor customCheckExecutor;
    private RubricDefinitionValidator validator;

    @BeforeEach
    void setUp() {
        customCheckExecutor = mock(CustomCheckExecutor.class);
        validator = new RubricDefinitionValidator(customCheckExecutor, FHIR_PATH,
                new ScoringPolicyValidator(), new ApplicableContextValidator(FHIR_CONTEXT), MAX_CHECKS);
    }

    private static JsonNode params(String json) {
        try {
            return JSON.readTree(json);
        } catch (Exception e) {
            throw new RuntimeException(e);
        }
    }

    private static CheckDto.CheckDtoBuilder check(String id, CheckType type, PiqiDimension dim) {
        return CheckDto.builder().id(id).type(type).dimension(dim)
                .severityOverride(Severity.ERROR).ordinal(0).enabled(true);
    }

    private static RubricVersionPayloadDto.RubricVersionPayloadDtoBuilder payload(CheckDto... checks) {
        return RubricVersionPayloadDto.builder()
                .id("piqi.core")
                .semver("1.0.0")
                .dimensions(List.of(PiqiDimension.values()))
                .scoringPolicy(params("{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\"}"))
                .checks(List.of(checks));
    }

    private static List<String> errorsOf(ThrowingCall call) {
        try {
            call.run();
        } catch (InvalidRubricDefinitionException e) {
            return e.getErrors();
        }
        throw new AssertionError("Expected InvalidRubricDefinitionException but nothing was thrown");
    }

    private interface ThrowingCall {
        void run();
    }

    //  Happy paths

    @Test
    @DisplayName("valid FHIRPATH check passes")
    void validFhirpath() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("valid VALUESET check passes")
    void validValueset() {
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}")).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("valid CUSTOM check (resolvable plug-in) passes")
    void validCustom() {
        when(customCheckExecutor.canResolve(any(), any())).thenReturn(true);
        var p = payload(check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY)
                .parameters(params("{\"customCheckId\":\"my-check\"}")).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("FHIR_CONFORMANCE / TERMINOLOGY need no parameters")
    void parameterlessTypes() {
        var p = payload(
                check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE).build(),
                check("chk2", CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY).ordinal(1).build()
        ).dimensions(List.of(PiqiDimension.CONFORMANCE, PiqiDimension.TERMINOLOGY)).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("valid scoringPolicy and applicableContext pass")
    void validPolicyAndContext() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build())
                .scoringPolicy(params("{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\"}"))
                .applicableContext(params("{\"fhirResources\":[\"Bundle\",\"Patient\"],\"workflowTags\":[\"submission\"]}"))
                .build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    //  Structural failures 

    @Test
    @DisplayName("empty checks -> rejected")
    void emptyChecks() {
        var p = RubricVersionPayloadDto.builder().id("piqi.core").semver("1.0.0")
                .dimensions(List.of(PiqiDimension.CONFORMANCE)).checks(List.of()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class)
                .hasMessageContaining("Invalid rubric definition");
    }

    @Test
    @DisplayName("blank id -> rejected")
    void blankId() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"x\"}")).build()).id("  ").build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("invalid semver -> rejected")
    void badSemver() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"x\"}")).build()).semver("v1").build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("duplicate check ids -> rejected")
    void duplicateCheckIds() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("dup", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\"}")).build(),
                check("dup", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"expression\":\"y\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("duplicate check id"));
    }

    @Test
    @DisplayName("missing dimension -> rejected")
    void missingDimension() {
        var p = payload(CheckDto.builder().id("chk1").type(CheckType.FHIRPATH)
                .severityOverride(Severity.ERROR).ordinal(0).enabled(true)
                .parameters(params("{\"expression\":\"x\"}")).build()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("check dimension not declared in rubric dimensions -> rejected")
    void undeclaredDimension() {
        var errors = errorsOf(() -> validator.validate(
                payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CURRENCY)
                        .parameters(params("{\"expression\":\"x\"}")).build())
                        .dimensions(List.of(PiqiDimension.CONFORMANCE)).build()));
        assertThat(errors).anyMatch(e -> e.contains("not declared in the rubric's dimensions"));
    }

    @Test
    @DisplayName("missing dimensions list -> rejected")
    void missingDimensions() {
        var errors = errorsOf(() -> validator.validate(
                payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\"}")).build())
                        .dimensions(null).build()));
        assertThat(errors).anyMatch(e -> e.contains("dimensions: at least one dimension is required"));
    }

    @Test
    @DisplayName("null entry / duplicate in dimensions -> rejected")
    void badDimensionEntries() {
        var errors = errorsOf(() -> validator.validate(
                payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\"}")).build())
                        .dimensions(Arrays.asList(PiqiDimension.CONFORMANCE, null, PiqiDimension.CONFORMANCE))
                        .build()));
        assertThat(errors)
                .anyMatch(e -> e.contains("must not contain null entries"))
                .anyMatch(e -> e.contains("duplicate dimension CONFORMANCE"));
    }

    @Test
    @DisplayName("missing severityOverride -> rejected")
    void missingSeverityOverride() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).severityOverride(null)
                        .parameters(params("{\"expression\":\"x\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("severityOverride is required"));
    }

    @Test
    @DisplayName("duplicate ordinal -> rejected")
    void duplicateOrdinal() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"y\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("duplicate ordinal 0"));
    }

    @Test
    @DisplayName("multiple checks without an ordinal are allowed")
    void nullOrdinalsAllowed() {
        var p = payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(null)
                        .parameters(params("{\"expression\":\"x\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(null)
                        .parameters(params("{\"expression\":\"y\"}")).build()
        ).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("mixing checks with and without ordinals is allowed")
    void mixedNullAndExplicitOrdinals() {
        var p = payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(null)
                        .parameters(params("{\"expression\":\"x\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(0)
                        .parameters(params("{\"expression\":\"y\"}")).build(),
                check("chk3", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"expression\":\"z\"}")).build()
        ).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("duplicate explicit ordinal is still rejected when null ordinals are present")
    void duplicateExplicitOrdinalAmongNulls() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(null)
                        .parameters(params("{\"expression\":\"x\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"expression\":\"y\"}")).build(),
                check("chk3", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"expression\":\"z\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("duplicate ordinal 1"));
        assertThat(errors).noneMatch(e -> e.contains("checks[chk1]"));
    }

    @Test
    @DisplayName("negative ordinal -> rejected by the domain validator")
    void negativeOrdinalRejected() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(-1)
                        .parameters(params("{\"expression\":\"x\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk1]: ordinal must be >= 0"));
    }

    @Test
    @DisplayName("two checks with the same type, dimension, and no parameters are duplicates")
    void duplicateDefinitionWithNullParameters() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE).ordinal(0).build(),
                check("chk2", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE).ordinal(1).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk2]: duplicate of check 'chk1'"));
    }

    @Test
    @DisplayName("two checks with the same type, dimension, and parameters -> rejected")
    void duplicateDefinition() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(0)
                        .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk2]: duplicate of check 'chk1'"));
    }

    @Test
    @DisplayName("duplicate detection is structural — parameter key order does not evade it")
    void duplicateDefinitionIgnoresKeyOrder() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(0)
                        .parameters(params("{\"expression\":\"x\",\"code\":\"k\"}")).build(),
                check("chk2", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(1)
                        .parameters(params("{\"code\":\"k\",\"expression\":\"x\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk2]: duplicate of check 'chk1'"));
    }

    @Test
    @DisplayName("same parameters under a different type or dimension are not duplicates")
    void sameParametersDifferentTypeAllowed() {
        var p = payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).ordinal(0)
                        .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build(),
                check("chk2", CheckType.COMPLETENESS, PiqiDimension.COMPLETENESS).ordinal(1)
                        .parameters(params("{\"expression\":\"Patient.name.exists()\"}")).build()
        ).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("more than max checks -> rejected; exactly max passes")
    void maxChecksCap() {
        var small = new RubricDefinitionValidator(customCheckExecutor, FHIR_PATH,
                new ScoringPolicyValidator(), new ApplicableContextValidator(FHIR_CONTEXT), 2);
        List<CheckDto> three = new ArrayList<>();
        for (int i = 0; i < 3; i++) {
            three.add(check("chk" + i, CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                    .ordinal(i).parameters(params("{\"expression\":\"x" + i + "\"}")).build());
        }
        var over = payload().checks(three).build();
        var errors = errorsOf(() -> small.validate(over));
        assertThat(errors).anyMatch(e -> e.contains("at most 2 checks are allowed (got 3)"));

        var atCap = payload().checks(three.subList(0, 2)).build();
        assertThatCode(() -> small.validate(atCap)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("all checks disabled -> rejected")
    void allChecksDisabled() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).enabled(false)
                        .parameters(params("{\"expression\":\"x\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("at least one check must be enabled"));
    }

    // Type/dimension coherence
    @Test
    @DisplayName("VALUESET with non-TERMINOLOGY dimension -> rejected")
    void valuesetWrongDimension() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.VALUESET, PiqiDimension.COMPLETENESS)
                        .parameters(params("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("type VALUESET must use dimension TERMINOLOGY, got COMPLETENESS"));
    }

    @ParameterizedTest
    @EnumSource(value = CheckType.class, names = {"COMPLETENESS", "PLAUSIBILITY", "CURRENCY", "TERMINOLOGY"})
    @DisplayName("self-named types must use their namesake dimension")
    void selfNamedTypesRequireNamesakeDimension(CheckType type) {
        PiqiDimension wrong = type.name().equals("COMPLETENESS")
                ? PiqiDimension.CURRENCY : PiqiDimension.COMPLETENESS;
        var builder = check("chk1", type, wrong);
        if (type != CheckType.TERMINOLOGY) {
            builder.parameters(params("{\"expression\":\"x\"}"));
        }
        var errors = errorsOf(() -> validator.validate(payload(builder.build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("type " + type + " must use dimension"));
    }

    @Test
    @DisplayName("FHIRPATH may use any declared dimension")
    void fhirpathAnyDimension() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CURRENCY)
                .parameters(params("{\"expression\":\"Patient.birthDate.exists()\"}")).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    //  Per-type parameter failures 

    @Test
    @DisplayName("FHIRPATH without expression -> rejected")
    void fhirpathMissingExpression() {
        var p = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE).build()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("invalid FHIRPath expression -> rejected")
    void invalidFhirPathExpression() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"Patient.name.exists(\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("invalid FHIRPath expression"));
    }

    @Test
    @DisplayName("unknown parameter key (typo) -> rejected")
    void unknownParameterKey() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expresion\":\"Patient.name.exists()\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("unknown property 'expresion'"));
    }

    @Test
    @DisplayName("oversized finding code parameter -> rejected")
    void codeTooLong() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\",\"code\":\"" + "c".repeat(129) + "\"}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("parameters.code: must be at most 128 characters"));
    }

    @Test
    @DisplayName("TERMINOLOGY: bad whitelist regex / non-boolean validateCodings -> rejected")
    void terminologyBadParameters() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY)
                        .parameters(params("{\"validateCodings\":\"yes\",\"valueSetWhitelistRegex\":\"[unclosed\"}")).build()
        ).build()));
        assertThat(errors)
                .anyMatch(e -> e.contains("validateCodings: must be a boolean"))
                .anyMatch(e -> e.contains("invalid regular expression"));
    }

    @Test
    @DisplayName("TERMINOLOGY rejects backreferences that the linear-time whitelist engine cannot execute")
    void terminologyRejectsBackreferences() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY)
                        .parameters(params("{\"valueSetWhitelistRegex\":\"^(a)\\\\1$\"}")).build()
        ).build()));

        assertThat(errors).anyMatch(e -> e.contains("invalid regular expression"));
    }

    @Test
    @DisplayName("VALUESET without path/valueSet -> rejected")
    void valuesetMissingParams() {
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY).build()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("VALUESET: invalid path FHIRPath and non-URI valueSet -> rejected")
    void valuesetBadParams() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                        .parameters(params("{\"path\":\"Observation..code(\",\"valueSet\":\"not a url\"}")).build()
        ).build()));
        assertThat(errors)
                .anyMatch(e -> e.contains("parameters.path: invalid FHIRPath expression"))
                .anyMatch(e -> e.contains("parameters.valueSet: must be a canonical URL"));
    }

    @Test
    @DisplayName("VALUESET: versioned canonical URL (|version) accepted")
    void valuesetVersionedCanonical() {
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"path\":\"Observation.code\",\"valueSet\":\"http://hl7.org/fhir/ValueSet/observation-codes|4.0.1\"}"))
                .build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("canonical URL edge cases: versioned accepted, double-pipe and blank version rejected")
    void canonicalUrlEdgeCases() {
        var ok = payload(check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"profiles\":[\"http://x/StructureDefinition/y|2.1.0\"]}")).build()).build();
        assertThatCode(() -> validator.validate(ok)).doesNotThrowAnyException();

        var doublePipe = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"profiles\":[\"http://x/sd|1|2\"]}")).build()).build()));
        assertThat(doublePipe).anyMatch(e -> e.contains("must be a canonical URL"));

        var blankVersion = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"profiles\":[\"http://x/sd|\"]}")).build()).build()));
        assertThat(blankVersion).anyMatch(e -> e.contains("must be a canonical URL"));
    }

    @Test
    @DisplayName("TERMINOLOGY with valid parameters passes")
    void terminologyValidParameters() {
        var p = payload(check("chk1", CheckType.TERMINOLOGY, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"validateCodings\":true,\"valueSetWhitelistRegex\":\"^http://hl7\\\\.org/.*$\"}"))
                .build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("CUSTOM with valid min/max passes")
    void customValidMinMax() {
        when(customCheckExecutor.canResolve(any(), any())).thenReturn(true);
        var p = payload(check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY)
                .parameters(params("{\"customCheckId\":\"numeric-range\",\"path\":\"Observation.value\",\"min\":0,\"max\":300}"))
                .build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("FHIR_CONFORMANCE: profiles must be unique canonical URLs, max 20")
    void conformanceBadProfiles() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIR_CONFORMANCE, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"profiles\":[\"not a url\",\"http://x/sd\",\"http://x/sd\"]}")).build()
        ).build()));
        assertThat(errors)
                .anyMatch(e -> e.contains("profiles[0]: must be a canonical URL"))
                .anyMatch(e -> e.contains("duplicate profile 'http://x/sd'"));
    }

    @Test
    @DisplayName("CUSTOM without customCheckId/className -> rejected")
    void customMissingIdentifier() {
        var p = payload(check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY).build()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("CUSTOM with unresolvable plug-in -> rejected")
    void customUnresolvable() {
        when(customCheckExecutor.canResolve(any(), any())).thenReturn(false);
        var p = payload(check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY)
                .parameters(params("{\"customCheckId\":\"ghost\"}")).build()).build();
        assertThatThrownBy(() -> validator.validate(p))
                .isInstanceOf(InvalidRubricDefinitionException.class);
    }

    @Test
    @DisplayName("CUSTOM: min > max and non-numeric min -> rejected")
    void customBadMinMax() {
        when(customCheckExecutor.canResolve(any(), any())).thenReturn(true);
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY)
                        .parameters(params("{\"customCheckId\":\"numeric-range\",\"min\":10,\"max\":5}")).build()
        ).build()));
        assertThat(errors).anyMatch(e -> e.contains("min (10.0) must be <= max (5.0)"));

        var errors2 = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY)
                        .parameters(params("{\"customCheckId\":\"numeric-range\",\"min\":\"low\"}")).build()
        ).build()));
        assertThat(errors2).anyMatch(e -> e.contains("parameters.min: must be a number"));
    }


    @Test
    @DisplayName("missing scoringPolicy -> rejected")
    void missingScoringPolicy() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"x\"}")).build()
        ).scoringPolicy(null).build()));
        assertThat(errors).anyMatch(e -> e.contains("scoringPolicy: is required"));
    }

    @Test
    @DisplayName("bad scoringPolicy and bad check accumulate in one exception")
    void multiErrorAccumulation() {
        var errors = errorsOf(() -> validator.validate(payload(
                check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                        .parameters(params("{\"expression\":\"Patient.name.exists(\"}")).build()
        ).scoringPolicy(params("{\"type\":\"bogus\"}")).build()));
        assertThat(errors)
                .anyMatch(e -> e.contains("invalid FHIRPath expression"))
                .anyMatch(e -> e.contains("scoringPolicy.type"));
    }

    //  VALUESET combinator mode (parameters.checks + matchMode ΓÇö folded into VALUESET, no separate check type)

    private static String combinatorChildren(String... childJson) {
        return "{\"matchMode\":\"ANY\",\"checks\":[" + String.join(",", childJson) + "]}";
    }

    @Test
    @DisplayName("valid VALUESET combinator (VALUESET branch OR'd with a FHIRPATH branch) passes")
    void validValueSetCombinator() {
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"sub1\",\"type\":\"VALUESET\",\"parameters\":{\"path\":\"Encounter.class\",\"valueSet\":\"http://x/vs\"}}",
                        "{\"id\":\"sub2\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"Encounter.class.code = 'IMP'\"}}"
                ))).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("VALUESET combinator with invalid matchMode -> rejected")
    void combinatorInvalidMatchMode() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"matchMode\":\"BOTH\",\"checks\":[{\"id\":\"sub1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}]}"))
                .build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("parameters.matchMode"));
    }

    @Test
    @DisplayName("VALUESET combinator with empty checks array -> rejected")
    void combinatorEmptyChecks() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"matchMode\":\"ANY\",\"checks\":[]}"))
                .build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("requires a non-empty parameters.checks array"));
    }

    @Test
    @DisplayName("VALUESET combinator branch that is itself a VALUESET combinator is allowed to nest")
    void combinatorNestingAllowed() {
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"sub1\",\"type\":\"VALUESET\",\"parameters\":{\"matchMode\":\"ALL\",\"checks\":[{\"id\":\"b1a\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}]}}"
                ))).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("VALUESET combinator nesting deeper than the max depth -> rejected")
    void combinatorNestingTooDeep() {
        // 6 levels of VALUESET-combinator-in-VALUESET-combinator, exceeding MAX_COMBINATOR_DEPTH (5)
        String built = "{\"id\":\"leaf\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}";
        for (int i = 0; i < 6; i++) {
            built = "{\"id\":\"sub" + i + "\",\"type\":\"VALUESET\",\"parameters\":{\"matchMode\":\"ANY\",\"checks\":[" + built + "]}}";
        }
        String inner = built;
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"matchMode\":\"ANY\",\"checks\":[" + inner + "]}"))
                .build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("nesting depth exceeds max"));
    }

    @Test
    @DisplayName("VALUESET combinator cannot mix 'checks' with direct-mode path/valueSet")
    void combinatorCannotMixWithDirectMode() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"path\":\"Encounter.class\",\"valueSet\":\"http://x/vs\",\"matchMode\":\"ANY\","
                        + "\"checks\":[{\"id\":\"sub1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}]}"))
                .build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("cannot combine 'checks'"));
    }

    @Test
    @DisplayName("VALUESET combinator branch missing id -> rejected")
    void combinatorChildMissingId() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}"
                ))).build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk1.checks[0]]: id is required"));
    }

    @Test
    @DisplayName("VALUESET combinator branch id over 128 characters -> rejected")
    void combinatorChildIdTooLong() {
        String longId = "x".repeat(129);
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"" + longId + "\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}"
                ))).build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk1.checks[0]].id: must be 3 to 128 characters"));
    }

    @Test
    @DisplayName("VALUESET combinator branch id at exactly 128 characters passes")
    void combinatorChildIdAtLimit() {
        String id128 = "x".repeat(128);
        var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"" + id128 + "\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}"
                ))).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @ParameterizedTest
    @ValueSource(strings = {"ab", "My_Check", "Check1", "check_1", "-check", "check-", "a..b", "check 1", "chéck"})
    @DisplayName("a check id that breaks the rubric id rule -> rejected")
    void checkIdFollowsRubricIdRule(String id) {
        var errors = errorsOf(() -> validator.validate(payload(check(id, CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"true\"}")).build()).build()));
        assertThat(errors).contains("checks[" + id + "].id: must be 3 to 128 characters and "
                + RubricVersionPayloadDto.ID_RULE);
    }

    @ParameterizedTest
    @ValueSource(strings = {"abc", "patient-birthdate", "obs.code.1", "a1.b2-c3"})
    @DisplayName("a check id that follows the rubric id rule passes")
    void checkIdThatFollowsTheRulePasses(String id) {
        var p = payload(check(id, CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"true\"}")).build()).build();
        assertThatCode(() -> validator.validate(p)).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("a check id of 128 characters passes, 129 is rejected")
    void checkIdLength() {
        var at = payload(check("x".repeat(128), CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"true\"}")).build()).build();
        assertThatCode(() -> validator.validate(at)).doesNotThrowAnyException();
        var errors = errorsOf(() -> validator.validate(payload(check("x".repeat(129), CheckType.FHIRPATH,
                PiqiDimension.CONFORMANCE).parameters(params("{\"expression\":\"true\"}")).build()).build()));
        assertThat(errors).anyMatch(e -> e.endsWith("].id: must be 3 to 128 characters and " + RubricVersionPayloadDto.ID_RULE));
    }

    @ParameterizedTest
    @ValueSource(strings = {"ab", "Leaf_1", "leaf-"})
    @DisplayName("a combinator branch id that breaks the rubric id rule -> rejected")
    void combinatorChildIdFollowsRubricIdRule(String id) {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"" + id + "\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}"
                ))).build()).build()));
        assertThat(errors).contains("checks[chk1.checks[0]].id: must be 3 to 128 characters and "
                + RubricVersionPayloadDto.ID_RULE);
    }

    @Test
    @DisplayName("checks tested on their own ($test-checks) are held to the same id rule")
    void checksOnTheirOwnFollowTheIdRule() {
        List<CheckDto> checks = List.of(check("Bad_Id", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"true\"}")).build());
        var errors = errorsOf(() -> validator.validateChecks(checks, params("{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\"}")));
        assertThat(errors).contains("checks[Bad_Id].id: must be 3 to 128 characters and " + RubricVersionPayloadDto.ID_RULE);
    }

    @Test
    @DisplayName("VALUESET combinator branch with an unknown type -> rejected")
    void combinatorChildUnknownType() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"sub1\",\"type\":\"NOT_A_TYPE\",\"parameters\":{}}"
                ))).build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("unknown type 'NOT_A_TYPE'"));
    }

    @Test
    @DisplayName("VALUESET combinator branch's own bad parameters (e.g. VALUESET missing valueSet) surface with a nested label")
    void combinatorChildBadParametersSurface() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params(combinatorChildren(
                        "{\"id\":\"sub1\",\"type\":\"VALUESET\",\"parameters\":{\"path\":\"Encounter.class\"}}"
                ))).build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("checks[chk1.checks[0]]: VALUESET requires parameters.valueSet"));
    }

    @Test
    @DisplayName("VALUESET combinator with unknown parameter key -> rejected")
    void combinatorUnknownParameterKey() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"matchMode\":\"ANY\",\"bogus\":true,\"checks\":[{\"id\":\"sub1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}]}"))
                .build()).build()));
        assertThat(errors).anyMatch(e -> e.contains("unknown property 'bogus'"));
    }

    @Test
    @DisplayName("a text parameter sent as a number or true/false is refused, not read as text; null is left alone")
    void textParametersMustBeText() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name.exists()\",\"failureMessage\":5,\"code\":true}"))
                .build()).build()));
        assertThat(errors).contains("checks[chk1].parameters.failureMessage: must be text (got 5)",
                "checks[chk1].parameters.code: must be text (got true)");

        assertThatCode(() -> validator.validate(payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name.exists()\",\"failureMessage\":null}"))
                .build()).build())).doesNotThrowAnyException();
    }

    @Test
    @DisplayName("a combinator branch's id or parameter sent as a number is refused")
    void combinatorTextMustBeText() {
        var errors = errorsOf(() -> validator.validate(payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"matchMode\":\"ANY\",\"checks\":[{\"id\":7,\"type\":\"FHIRPATH\","
                        + "\"parameters\":{\"expression\":12}}]}"))
                .build()).build()));
        assertThat(errors).contains("checks[chk1.checks[0]].id: must be text (got 7)",
                "checks[chk1.checks[0]].parameters.expression: must be text (got 12)");
    }

    @Test
    @DisplayName("text parameters: at most 4000 characters, in a check and in a combinator child")
    void longTextParameter() {
        String longest = "x".repeat(RubricDefinitionValidator.MAX_TEXT_PARAMETER_LENGTH);
        var atLimit = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name\",\"failureMessage\":\"" + longest + "\"}")).build()).build();
        assertThatCode(() -> validator.validate(atLimit)).doesNotThrowAnyException();

        var over = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name\",\"failureMessage\":\"" + longest + "x\"}")).build()).build();
        assertThat(errorsOf(() -> validator.validate(over))).containsExactly(
                "checks[chk1].parameters.failureMessage: must be at most 4000 characters (got 4001)");

        var child = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY)
                .parameters(params("{\"checks\":[{\"id\":\"sub1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"Patient.name\","
                        + "\"failureMessage\":\"" + longest + "x\"}}]}")).build()).build();
        assertThat(errorsOf(() -> validator.validate(child))).containsExactly(
                "checks[chk1.checks[0]].parameters.failureMessage: must be at most 4000 characters (got 4001)");
    }

    @Test
    @DisplayName("a definition with thousands of problems is refused with a short list")
    void thousandsOfProblems() {
        // deep nesting, and far more children than a combinator may have, each with a weight it must not have
        String children = "{\"weight\":1},".repeat(20_000) + "{\"weight\":1}";
        String nested = "{\"checks\":[{\"parameters\":".repeat(300) + "{\"checks\":[" + children + "]}" + "}]}".repeat(300);
        for (String parameters : List.of(nested, "{\"checks\":[" + children + "]}")) {
            var p = payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY).parameters(params(parameters)).build())
                    .scoringPolicy(params("{\"type\":\"piqi-check-score\"}")).build();
            assertThat(String.join("", errorsOf(() -> validator.validate(p)))).hasSizeLessThan(50_000);
        }
    }

    @ParameterizedTest
    @CsvSource(delimiter = '|', value = {
            "'type':'fhirpath'                                 | checks[chk1.checks[0]]: unknown type 'fhirpath'",
            "'type':'FHIRPATH','Weight':2                      | checks[chk1.checks[0]]: unknown property 'Weight'",
            "'type':'FHIRPATH','SeverityOverride':'WARNING'    | checks[chk1.checks[0]]: unknown property 'SeverityOverride'",
            "'type':'FHIRPATH','severityOverride':'warning'    | checks[chk1.checks[0]].severityOverride: must be one of [ERROR, WARNING, INFORMATION] (got \"warning\")",
            "'type':'FHIRPATH','dimension':'Currency'          | checks[chk1.checks[0]].dimension: must be one of [CONFORMANCE, TERMINOLOGY, COMPLETENESS, PLAUSIBILITY, CURRENCY] (got \"Currency\")"
    }, quoteCharacter = '`')
    @DisplayName("a combinator child's names must be exact, capitals included")
    void childNamesAreExact(String fields, String error) {
        assertThat(errorsOf(() -> validator.validate(combinator("ANY", fields)))).containsExactly(error);
    }

    @Test
    @DisplayName("matchMode must be exact; a child may give any field a check has")
    void matchModeIsExact() {
        assertThat(errorsOf(() -> validator.validate(combinator("any", "'type':'FHIRPATH'")))).singleElement().asString()
                .startsWith("checks[chk1].parameters.matchMode: must be one of ").endsWith("(got 'any')");
        assertThatCode(() -> validator.validate(combinator("ALL", "'type':'FHIRPATH','dimension':'CURRENCY',"
                + "'severityOverride':'WARNING','ordinal':1,'enabled':true"))).doesNotThrowAnyException();
    }

    private static RubricVersionPayloadDto combinator(String matchMode, String childFields) {
        return payload(check("chk1", CheckType.VALUESET, PiqiDimension.TERMINOLOGY).parameters(params(("{'matchMode':'"
                + matchMode + "','checks':[{'id':'sub1','parameters':{'expression':'Patient.name'}," + childFields + "}]}")
                .replace('\'', '"'))).build()).build();
    }

    @Test
    @DisplayName("an absurdly long value is shortened in every message that quotes one")
    void longValuesAreShortened() {
        String x = "x".repeat(50_000);
        for (String fields : List.of("'type':'" + x + "'", "'type':'FHIRPATH','" + x + "':1",
                "'type':'FHIRPATH','severityOverride':'" + x + "'", "'type':'CUSTOM','parameters':{'customCheckId':'" + x + "'}",
                "'type':'FHIRPATH','parameters':{'expression':'Patient.name','code':['" + x + "']}",
                "'type':'FHIRPATH','parameters':{'expression':'Patient.name','" + x + "':1}", "'type':'FHIRPATH','id':['" + x + "']")) {
            assertThat(errorsOf(() -> validator.validate(combinator("ANY", fields)))).isNotEmpty()
                    .allSatisfy(e -> assertThat(e).hasSizeLessThan(300).doesNotContain("left out"))
                    .anySatisfy(e -> assertThat(e).contains("... [50").contains(" characters]"));
        }
        assertThat(errorsOf(() -> validator.validate(combinator(x.substring(0, 3_000), "'type':'FHIRPATH'")))).singleElement().asString()
                .endsWith("(got '" + "x".repeat(30) + "... [3000 characters]')");
        var context = payload(check("chk1", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE)
                .parameters(params("{\"expression\":\"Patient.name\"}")).build())
                .applicableContext(params("{\"fhirResources\":[\"" + x + "\"]}")).build();
        assertThat(errorsOf(() -> validator.validate(context))).singleElement().asString()
                .endsWith("... [50000 characters]' is not a valid FHIR R4 resource type");
    }
}
