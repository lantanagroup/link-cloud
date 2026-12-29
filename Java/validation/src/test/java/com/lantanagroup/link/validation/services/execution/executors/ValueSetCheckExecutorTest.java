package com.lantanagroup.link.validation.services.execution.executors;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.r4.model.Coding;
import org.hl7.fhir.r4.model.Observation;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.ObjectProvider;

import java.util.List;

import static org.assertj.core.api.Assertions.assertThat;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.when;

class ValueSetCheckExecutorTest {

    private static final FhirContext FHIR_CONTEXT = FhirContext.forR4();
    private static final IFhirPath FHIR_PATH = FHIR_CONTEXT.newFhirPath();

    private final ValidationSupportChain chain = mock(ValidationSupportChain.class);
    private final CheckExecutorRegistry registry = mock(CheckExecutorRegistry.class);
    @SuppressWarnings("unchecked")
    private final ObjectProvider<CheckExecutorRegistry> registryProvider = mock(ObjectProvider.class);
    private final ValueSetCheckExecutor executor;

    {
        when(registryProvider.getObject()).thenReturn(registry);
        executor = new ValueSetCheckExecutor(FHIR_PATH, chain, new ObjectMapper(), registryProvider, CodeLookupWarmerTest.sequential(chain));
    }

    private static ExecutionContext contextWithCoding(String system, String code) {
        Observation obs = new Observation();
        obs.getCode().addCoding(new Coding(system, code, "display"));
        return ExecutionContext.builder().resource(obs).build();
    }

    private static RubricCheck check(String parametersJson) {
        return RubricCheck.builder()
                .checkLocalId("vs-1")
                .dimension(PiqiDimension.TERMINOLOGY)
                .parametersJson(parametersJson)
                .build();
    }

    @Test
    @DisplayName("supports VALUESET")
    void supportsValueSet() {
        assertThat(executor.supports()).isEqualTo(CheckType.VALUESET);
    }

    @Test
    @DisplayName("a code outside the value set produces a membership-failed finding")
    void codeOutsideValueSetFails() {
        IValidationSupport.CodeValidationResult result = mock(IValidationSupport.CodeValidationResult.class);
        when(result.isOk()).thenReturn(false);
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("9999-9"), any(), eq("http://x/vs")))
                .thenReturn(result);

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "9999-9"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).getCode()).isEqualTo("valueset-membership-failed");
        assertThat(findings.get(0).getLocation()).isEqualTo("Observation");
        assertThat(findings.get(0).getExpression()).isEqualTo("Observation.code");
    }

    @Test
    @DisplayName("each finding names the bundle entry it is about, not the check's path")
    void findingsNameTheirResource() {
        IValidationSupport.CodeValidationResult notMember = mock(IValidationSupport.CodeValidationResult.class);
        when(notMember.isOk()).thenReturn(false);
        IValidationSupport.CodeValidationResult member = mock(IValidationSupport.CodeValidationResult.class);
        when(member.isOk()).thenReturn(true);
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("9999-9"), any(), eq("http://x/vs"))).thenReturn(notMember);
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("1234-5"), any(), eq("http://x/vs"))).thenReturn(member);

        Observation good = new Observation();
        good.setId("good");
        good.getCode().addCoding(new Coding("http://loinc.org", "1234-5", null));
        Observation bad = new Observation();
        bad.setId("bad");
        bad.getCode().addCoding(new Coding("http://loinc.org", "9999-9", null));
        ExecutionContext context = ExecutionContext.builder().bundleEntries(List.of(good, bad)).build();

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"), context);

        assertThat(findings).extracting(RawFinding::getLocation).containsExactly("Observation/bad");
    }

    @Test
    @DisplayName("in a bundle, the path is evaluated only on entries of the type it starts with")
    void onlyEntriesOfThePathsTypeAreEvaluated() {
        IFhirPath fhirPath = mock(IFhirPath.class);
        when(fhirPath.evaluate(any(), any(String.class), eq(org.hl7.fhir.instance.model.api.IBase.class))).thenReturn(List.of());
        ValueSetCheckExecutor filtering = new ValueSetCheckExecutor(fhirPath, chain, new ObjectMapper(), registryProvider, CodeLookupWarmerTest.sequential(chain));
        Observation observation = new Observation();
        org.hl7.fhir.r4.model.Patient patient = new org.hl7.fhir.r4.model.Patient();
        ExecutionContext context = ExecutionContext.builder().bundleEntries(List.of(patient, observation, patient)).build();

        filtering.execute(check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"), context);

        verify(fhirPath).evaluate(eq(observation), eq("Observation.code"), any());
        verify(fhirPath, never()).evaluate(eq(patient), any(String.class), any());
    }

    @Test
    @DisplayName("a path starting with Resource reaches every entry, as FHIRPath matches it against every resource")
    void aPathStartingWithAnAbstractTypeIsEvaluatedOnEveryEntry() {
        IValidationSupport.CodeValidationResult notMember = mock(IValidationSupport.CodeValidationResult.class);
        when(notMember.isOk()).thenReturn(false);
        when(chain.validateCode(any(), any(), eq("http://x/cs"), eq("bad"), any(), eq("http://x/vs"))).thenReturn(notMember);

        Observation observation = new Observation();
        observation.setId("o1");
        observation.getMeta().addSecurity(new Coding("http://x/cs", "bad", null));
        org.hl7.fhir.r4.model.Patient patient = new org.hl7.fhir.r4.model.Patient();
        patient.setId("p1");
        patient.getMeta().addSecurity(new Coding("http://x/cs", "bad", null));
        ExecutionContext context = ExecutionContext.builder().bundleEntries(List.of(observation, patient)).build();

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Resource.meta.security\",\"valueSet\":\"http://x/vs\"}"), context);

        assertThat(findings).extracting(RawFinding::getLocation).containsExactlyInAnyOrder("Observation/o1", "Patient/p1");
    }

    @Test
    @DisplayName("an unresolvable value set yields a not-evaluated (INCONCLUSIVE) finding, not a membership failure")
    void unresolvableValueSetIsNotEvaluated() {
        IValidationSupport.CodeValidationResult result = mock(IValidationSupport.CodeValidationResult.class);
        when(result.isOk()).thenReturn(false);
        when(result.getMessage()).thenReturn("Unable to expand ValueSet http://x/vs");
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("9999-9"), any(), eq("http://x/vs")))
                .thenReturn(result);

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "9999-9"));

        assertThat(findings).hasSize(1);
        RawFinding f = findings.get(0);
        assertThat(f.getCode()).isEqualTo("binding-not-evaluated");
        assertThat(f.getSeverity()).isEqualTo(Severity.INFORMATION);
        assertThat(f.isNotEvaluated()).isTrue();
    }

    @Test
    @DisplayName("structured NOT_FOUND issue -> not-evaluated, even when the message reads like a membership failure")
    void structuredNotFoundIsNotEvaluated() {
        IValidationSupport.CodeValidationResult result = mock(IValidationSupport.CodeValidationResult.class);
        when(result.isOk()).thenReturn(false);
        when(result.getMessage()).thenReturn("The code '9999-9' is not in the value set http://x/vs");
        when(result.getCodeValidationIssues()).thenReturn(List.of(
                new IValidationSupport.CodeValidationIssue("x", IValidationSupport.IssueSeverity.ERROR,
                        IValidationSupport.CodeValidationIssueCode.NOT_FOUND,
                        IValidationSupport.CodeValidationIssueCoding.NOT_FOUND)));
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("9999-9"), any(), eq("http://x/vs")))
                .thenReturn(result);

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "9999-9"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).getCode()).isEqualTo("binding-not-evaluated");
        assertThat(findings.get(0).isNotEvaluated()).isTrue();
    }

    @Test
    @DisplayName("structured NOT_IN_VS issue -> genuine membership failure, even when the message reads like a resolution error")
    void structuredNotInVsIsGenuine() {
        IValidationSupport.CodeValidationResult result = mock(IValidationSupport.CodeValidationResult.class);
        when(result.isOk()).thenReturn(false);
        when(result.getMessage()).thenReturn("could not be resolved");
        when(result.getCodeValidationIssues()).thenReturn(List.of(
                new IValidationSupport.CodeValidationIssue("x", IValidationSupport.IssueSeverity.ERROR,
                        IValidationSupport.CodeValidationIssueCode.CODE_INVALID,
                        IValidationSupport.CodeValidationIssueCoding.NOT_IN_VS)));
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("9999-9"), any(), eq("http://x/vs")))
                .thenReturn(result);

        List<RawFinding> findings = executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "9999-9"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).getCode()).isEqualTo("valueset-membership-failed");
        assertThat(findings.get(0).isNotEvaluated()).isFalse();
    }

    @Test
    @DisplayName("a code in the value set produces no findings")
    void codeInValueSetPasses() {
        IValidationSupport.CodeValidationResult result = mock(IValidationSupport.CodeValidationResult.class);
        when(result.isOk()).thenReturn(true);
        when(chain.validateCode(any(), any(), any(), any(), any(), any())).thenReturn(result);

        assertThat(executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "1234-5"))).isEmpty();
    }

    @Test
    @DisplayName("membership is asked with system and code only, never the coding's display")
    void membershipIsAskedWithoutDisplay() {
        IValidationSupport.CodeValidationResult member = mock(IValidationSupport.CodeValidationResult.class);
        when(member.isOk()).thenReturn(true);
        when(chain.validateCode(any(), any(), eq("http://loinc.org"), eq("6690-2"), eq(null), eq("http://x/vs")))
                .thenReturn(member);

        assertThat(executor.execute(
                check("{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "6690-2"))).isEmpty();

        verify(chain, never()).validateCode(any(), any(), any(), any(), eq("display"), any());
    }

    @Test
    @DisplayName("missing path or valueSet -> no findings")
    void missingParametersProducesNoFindings() {
        assertThat(executor.execute(check("{\"valueSet\":\"http://x/vs\"}"),
                contextWithCoding("http://loinc.org", "1234-5"))).isEmpty();
        assertThat(executor.execute(check("{\"path\":\"Observation.code\"}"),
                contextWithCoding("http://loinc.org", "1234-5"))).isEmpty();
    }

    //  Combinator mode (parameters.checks + matchMode)

    private static RawFinding failingFinding(String code) {
        return RawFinding.builder().checkLocalId("child").dimension(PiqiDimension.TERMINOLOGY)
                .severity(Severity.ERROR).code(code).message("branch failed: " + code).build();
    }

    private static RawFinding notEvaluatedFinding() {
        return RawFinding.builder().checkLocalId("child").dimension(PiqiDimension.TERMINOLOGY)
                .severity(Severity.INFORMATION).notEvaluated(true).code("not-evaluated").message("unresolved").build();
    }

    @Test
    @DisplayName("combinator ANY: one passing branch is enough, even if another branch fails")
    void combinatorAnyPassesOnFirstSatisfiedBranch() {
        CheckExecutor fhirpathExec = mock(CheckExecutor.class);
        CheckExecutor customExec = mock(CheckExecutor.class);
        when(registry.get(CheckType.FHIRPATH)).thenReturn(fhirpathExec);
        when(registry.get(CheckType.CUSTOM)).thenReturn(customExec);
        when(fhirpathExec.execute(any(), any())).thenReturn(List.of(failingFinding("f1")));
        when(customExec.execute(any(), any())).thenReturn(List.of());

        List<RawFinding> findings = executor.execute(check(
                "{\"matchMode\":\"ANY\",\"checks\":["
                        + "{\"id\":\"b1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}},"
                        + "{\"id\":\"b2\",\"type\":\"CUSTOM\",\"parameters\":{}}]}"),
                contextWithCoding("http://loinc.org", "1234-5"));

        assertThat(findings).isEmpty();
    }

    @Test
    @DisplayName("combinator ANY: every branch fails -> single summarizing finding")
    void combinatorAnyAllFail() {
        CheckExecutor fhirpathExec = mock(CheckExecutor.class);
        CheckExecutor customExec = mock(CheckExecutor.class);
        when(registry.get(CheckType.FHIRPATH)).thenReturn(fhirpathExec);
        when(registry.get(CheckType.CUSTOM)).thenReturn(customExec);
        when(fhirpathExec.execute(any(), any())).thenReturn(List.of(failingFinding("f1")));
        when(customExec.execute(any(), any())).thenReturn(List.of(failingFinding("f2")));

        List<RawFinding> findings = executor.execute(check(
                "{\"matchMode\":\"ANY\",\"code\":\"combo-failed\",\"checks\":["
                        + "{\"id\":\"b1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}},"
                        + "{\"id\":\"b2\",\"type\":\"CUSTOM\",\"parameters\":{}}]}"),
                contextWithCoding("http://loinc.org", "1234-5"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).getCode()).isEqualTo("combo-failed");
        assertThat(findings.get(0).getMessage()).contains("f1").contains("f2");
    }

    @Test
    @DisplayName("combinator ANY: every branch inconclusive -> single not-evaluated finding")
    void combinatorAnyAllInconclusive() {
        CheckExecutor fhirpathExec = mock(CheckExecutor.class);
        when(registry.get(CheckType.FHIRPATH)).thenReturn(fhirpathExec);
        when(fhirpathExec.execute(any(), any())).thenReturn(List.of(notEvaluatedFinding()));

        List<RawFinding> findings = executor.execute(check(
                "{\"matchMode\":\"ANY\",\"checks\":[{\"id\":\"b1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}}]}"),
                contextWithCoding("http://loinc.org", "1234-5"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).isNotEvaluated()).isTrue();
    }

    @Test
    @DisplayName("combinator ALL: one failing branch fails the whole check")
    void combinatorAllOneBranchFails() {
        CheckExecutor fhirpathExec = mock(CheckExecutor.class);
        CheckExecutor customExec = mock(CheckExecutor.class);
        when(registry.get(CheckType.FHIRPATH)).thenReturn(fhirpathExec);
        when(registry.get(CheckType.CUSTOM)).thenReturn(customExec);
        when(fhirpathExec.execute(any(), any())).thenReturn(List.of());
        when(customExec.execute(any(), any())).thenReturn(List.of(failingFinding("f2")));

        List<RawFinding> findings = executor.execute(check(
                "{\"matchMode\":\"ALL\",\"checks\":["
                        + "{\"id\":\"b1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}},"
                        + "{\"id\":\"b2\",\"type\":\"CUSTOM\",\"parameters\":{}}]}"),
                contextWithCoding("http://loinc.org", "1234-5"));

        assertThat(findings).hasSize(1);
        assertThat(findings.get(0).getMessage()).contains("f2");
    }

    @Test
    @DisplayName("combinator ALL: every branch passes -> no findings")
    void combinatorAllAllPass() {
        CheckExecutor fhirpathExec = mock(CheckExecutor.class);
        CheckExecutor customExec = mock(CheckExecutor.class);
        when(registry.get(CheckType.FHIRPATH)).thenReturn(fhirpathExec);
        when(registry.get(CheckType.CUSTOM)).thenReturn(customExec);
        when(fhirpathExec.execute(any(), any())).thenReturn(List.of());
        when(customExec.execute(any(), any())).thenReturn(List.of());

        List<RawFinding> findings = executor.execute(check(
                "{\"matchMode\":\"ALL\",\"checks\":["
                        + "{\"id\":\"b1\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"x\"}},"
                        + "{\"id\":\"b2\",\"type\":\"CUSTOM\",\"parameters\":{}}]}"),
                contextWithCoding("http://loinc.org", "1234-5"));

        assertThat(findings).isEmpty();
    }

    @Test
    @DisplayName("empty checks array falls back to direct-mode requirements (no path/valueSet -> no findings)")
    void emptyChecksArrayFallsBackToDirectMode() {
        assertThat(executor.execute(check("{\"matchMode\":\"ANY\",\"checks\":[]}"),
                contextWithCoding("http://loinc.org", "1234-5"))).isEmpty();
    }
}
