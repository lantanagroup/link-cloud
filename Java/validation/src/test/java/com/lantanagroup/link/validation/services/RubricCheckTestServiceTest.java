package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.configs.ValidationPolicyConfig;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.CategorySeverity;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.enums.CheckTestOutcome;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RollupStrategy;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.ScoringPolicyType;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.exceptions.InvalidRubricDefinitionException;
import com.lantanagroup.link.validation.exceptions.InvalidRubricRequestException;
import com.lantanagroup.link.validation.exceptions.RubricSampleUnavailableException;
import com.lantanagroup.link.validation.exceptions.RubricCheckTestBusyException;
import com.lantanagroup.link.validation.models.CheckDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto;
import com.lantanagroup.link.validation.models.CheckTestResultDto.CheckResult;
import com.lantanagroup.link.validation.models.CheckTestResultDto.ChildResult;
import com.lantanagroup.link.validation.models.ScoreBreakdownEntryDto;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.services.categoryoverride.CategoryOverrideEngine;
import com.lantanagroup.link.validation.services.categoryoverride.CategorySequenceProvider;
import com.lantanagroup.link.validation.services.execution.BundleReferenceResolver;
import com.lantanagroup.link.validation.services.execution.TestChecksRoutingExecutor;
import com.lantanagroup.link.validation.services.execution.CheckExecutorRegistry;
import com.lantanagroup.link.validation.services.execution.executors.CompletenessCheckExecutor;
import com.lantanagroup.link.validation.services.execution.executors.CurrencyCheckExecutor;
import com.lantanagroup.link.validation.services.execution.executors.CustomCheckExecutor;
import com.lantanagroup.link.validation.services.execution.executors.FhirPathCheckExecutor;
import com.lantanagroup.link.validation.services.execution.executors.PlausibilityCheckExecutor;
import com.lantanagroup.link.validation.services.execution.executors.ValueSetCheckExecutor;
import com.lantanagroup.link.validation.services.scoring.FindingStatusResolver;
import com.lantanagroup.link.validation.services.scoring.ScoringPolicyResolver;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.junit.jupiter.api.DisplayName;
import org.junit.jupiter.api.Nested;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.beans.factory.ObjectProvider;
import org.springframework.boot.test.system.CapturedOutput;
import org.springframework.boot.test.system.OutputCaptureExtension;
import org.springframework.core.io.ByteArrayResource;

import java.math.BigDecimal;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicReference;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.assertj.core.api.Assertions.catchThrowable;
import static org.assertj.core.api.Assertions.entry;
import static org.mockito.ArgumentMatchers.any;
import static org.mockito.ArgumentMatchers.anyList;
import static org.mockito.ArgumentMatchers.eq;
import static org.mockito.Mockito.doAnswer;
import static org.mockito.Mockito.mock;
import static org.mockito.Mockito.never;
import static org.mockito.Mockito.verify;
import static org.mockito.Mockito.verifyNoInteractions;
import static org.mockito.Mockito.when;

/**
 * N3 through the real rule checks, the real run path every evaluation takes (executors, category override, scoring
 * status) and the real FHIRPath and VALUESET executors, against a small sample. Only terminology answers, the category
 * table and the CUSTOM plug-in are stubbed.
 */
@ExtendWith(OutputCaptureExtension.class)
class RubricCheckTestServiceTest {

    private static final FhirContext FHIR_CONTEXT = FhirContext.forR4();
    private static final IFhirPath FHIR_PATH = FHIR_CONTEXT.newFhirPath();
    private static final int MAX_CHECKS = 5;
    private static final CheckTestInputReader INPUT_READER =
            new CheckTestInputReader(FHIR_CONTEXT, RubricSampleService.DEFAULT_MAX_BYTES);

    // a patient with two given names, a normal and an implausible temperature, and a coded observation
    static final String SAMPLE = """
            {"resourceType":"Bundle","type":"collection","entry":[
              {"resource":{"resourceType":"Patient","id":"p1","gender":"female","name":[{"given":["Ann","Bea"]}]}},
              {"resource":{"resourceType":"Observation","id":"obs-1","status":"final",
                "code":{"coding":[{"system":"http://loinc.org","code":"8310-5"}]},"valueQuantity":{"value":37}}},
              {"resource":{"resourceType":"Observation","id":"obs-2","status":"final",
                "code":{"coding":[{"system":"http://loinc.org","code":"8310-5"}]},"valueQuantity":{"value":45}}}
            ]}""";

    private final ObjectMapper objectMapper = new ObjectMapper();
    private final ValidationSupportChain chain = mock(ValidationSupportChain.class);
    private final CustomCheckExecutor custom = mock(CustomCheckExecutor.class);
    private final CategorizationService categorizationService = mock(CategorizationService.class);
    private final RubricVersionRepository versionRepository = mock(RubricVersionRepository.class);
    private final RubricResultPersister persister = mock(RubricResultPersister.class);
    private final RubricVersionResolver resolver = mock(RubricVersionResolver.class);
    private final ValidationPolicyConfig policyConfig = new ValidationPolicyConfig();
    private final RubricDefinitionValidator definitionValidator = new RubricDefinitionValidator(
            custom, FHIR_PATH, new ScoringPolicyValidator(), new ApplicableContextValidator(FHIR_CONTEXT), MAX_CHECKS);
    private final RubricExecutionService executionService;
    private final ResultEnvelopeAssembler envelopeAssembler;

    // the policy most tests score with: each dimension's worst check, then the worst dimension
    static final JsonNode POLICY = policy("{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\"}");

    static JsonNode policy(String json) {
        try {
            return new ObjectMapper().readTree(json);
        } catch (Exception e) {
            throw new IllegalArgumentException(e);
        }
    }

    {
        when(custom.supports()).thenReturn(CheckType.CUSTOM);
        AtomicReference<CheckExecutorRegistry> registryRef = new AtomicReference<>();
        @SuppressWarnings("unchecked")
        ObjectProvider<CheckExecutorRegistry> registryProvider = mock(ObjectProvider.class);
        when(registryProvider.getObject()).thenAnswer(i -> registryRef.get());
        FhirPathCheckExecutor fhirPath = new FhirPathCheckExecutor(FHIR_PATH, objectMapper);
        registryRef.set(new CheckExecutorRegistry(List.of(fhirPath,
                new CompletenessCheckExecutor(fhirPath), new PlausibilityCheckExecutor(fhirPath),
                new CurrencyCheckExecutor(fhirPath),
                new ValueSetCheckExecutor(FHIR_PATH, chain, objectMapper, registryProvider,
                        new com.lantanagroup.link.validation.services.execution.CodeLookupWarmer(chain, null, 1)), custom)));
        ScoreAggregator scoreAggregator = new ScoreAggregator(new FindingStatusResolver());
        envelopeAssembler = new ResultEnvelopeAssembler(objectMapper, scoreAggregator,
                new ScoringPolicyResolver(policyConfig, objectMapper), policyConfig);
        executionService = new RubricExecutionService(resolver, versionRepository, registryRef.get(),
                envelopeAssembler,
                new CategoryOverrideEngine(categorizationService, new CategorySequenceProvider(objectMapper), policyConfig),
                scoreAggregator, persister, FHIR_CONTEXT, objectMapper, Runnable::run,
                new BundleReferenceResolver(), false);
    }

    private RubricCheckTestService service(String sample) {
        RubricSampleService samples = new RubricSampleService(objectMapper, "", RubricSampleService.DEFAULT_MAX_BYTES,
                new ByteArrayResource(sample.getBytes(StandardCharsets.UTF_8)));
        return new RubricCheckTestService(definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper);
    }

    private CheckTestResultDto test(CheckDto... checks) {
        return service(SAMPLE).test(List.of(checks), POLICY, null, null);
    }

    private CheckDto check(String id, CheckType type, PiqiDimension dimension, Severity severity, String parameters) {
        try {
            return CheckDto.builder().id(id).type(type).dimension(dimension).severityOverride(severity)
                    .parameters(parameters != null ? objectMapper.readTree(parameters) : null).build();
        } catch (Exception e) {
            throw new IllegalArgumentException(e);
        }
    }

    private CheckDto fhirPath(String id, String expression) {
        return check(id, CheckType.FHIRPATH, PiqiDimension.CONFORMANCE, Severity.ERROR,
                "{\"expression\":\"" + expression + "\"}");
    }

    private static CheckResult only(CheckTestResultDto result) {
        assertThat(result.results()).hasSize(1);
        return result.results().get(0);
    }

    @Nested
    @DisplayName("outcomes")
    class Outcomes {

        @Test
        @DisplayName("a check that finds nothing passes, with no findings and the check's own fields echoed")
        void pass() {
            CheckResult result = only(test(fhirPath("gender", "Patient.gender.exists()")));

            assertThat(result.checkId()).isEqualTo("gender");
            assertThat(result.type()).isEqualTo(CheckType.FHIRPATH);
            assertThat(result.dimension()).isEqualTo(PiqiDimension.CONFORMANCE);
            assertThat(result.severity()).isEqualTo(Severity.ERROR);
            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.note()).isNull();
            assertThat(result.durationMs()).isGreaterThanOrEqualTo(0);
            assertThat(result.findings()).isEmpty();
            assertThat(result.children()).isNull();
        }

        @Test
        @DisplayName("an ERROR check that finds something fails, with a finding that says where and what")
        void fail() {
            CheckResult result = only(test(check("temp", CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
                    Severity.ERROR, "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\","
                            + "\"failureMessage\":\"Temperature is implausible\",\"code\":\"temp-range\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.FAIL);
            assertThat(result.note()).isNull();
            assertThat(result.findings()).singleElement().satisfies(f -> {
                assertThat(f.severity()).isEqualTo(Severity.ERROR);
                assertThat(f.code()).isEqualTo("temp-range");
                assertThat(f.message()).isEqualTo("Temperature is implausible");
                assertThat(f.location()).isEqualTo("Observation/obs-2");
                assertThat(f.expression()).isEqualTo("Observation.value.ofType(Quantity).value < 43");
            });
        }

        @Test
        @DisplayName("a WARNING check that finds something passes, as scoring sees it, and its findings are still listed")
        void warningPasses() {
            CheckResult result = only(test(check("temp", CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
                    Severity.WARNING, "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.severity()).isEqualTo(Severity.WARNING);
            assertThat(result.findings()).singleElement()
                    .satisfies(f -> assertThat(f.severity()).isEqualTo(Severity.WARNING));
        }

        @Test
        @DisplayName("an INFORMATION check that finds something passes")
        void informationPasses() {
            CheckResult result = only(test(check("temp", CheckType.CURRENCY, PiqiDimension.CURRENCY,
                    Severity.INFORMATION, "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.findings()).hasSize(1);
        }

        @Test
        @DisplayName("an expression that throws on the sample's data is an ERROR, with the reason in the note")
        void expressionThrows() {
            CheckResult result = only(test(fhirPath("given", "Patient.name.given.single() = 'Ann'")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.ERROR);
            assertThat(result.note()).startsWith("FHIRPath evaluation error:");
            assertThat(result.findings()).singleElement()
                    .satisfies(f -> assertThat(f.code()).isEqualTo("fhirpath-evaluation-error"));
        }

        @Test
        @DisplayName("a check that throws while running is an ERROR, and the checks after it still run")
        void checkThrows() {
            when(custom.canResolve("boom", null)).thenReturn(true);
            when(custom.execute(any(), any())).thenThrow(new IllegalStateException("plug-in broke"));

            CheckTestResultDto result = test(
                    check("boom", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY, Severity.ERROR,
                            "{\"customCheckId\":\"boom\"}"),
                    fhirPath("gender", "Patient.gender.exists()"));

            assertThat(result.results()).extracting(CheckResult::outcome)
                    .containsExactly(CheckTestOutcome.ERROR, CheckTestOutcome.PASS);
            assertThat(result.results().get(0).note()).isEqualTo("Check execution failed");
            assertThat(result.results().get(0).findings()).singleElement()
                    .satisfies(f -> assertThat(f.code()).isEqualTo(RubricExecutionService.CHECK_EXECUTION_ERROR));
        }

        @Test
        @DisplayName("a check that could not be evaluated (a value set that cannot be resolved) is SKIPPED, with the reason")
        void notEvaluatedIsSkipped() {
            unresolvableValueSet();

            CheckResult result = only(test(check("chk-vs", CheckType.VALUESET, PiqiDimension.TERMINOLOGY,
                    Severity.ERROR, "{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.SKIPPED);
            assertThat(result.note()).contains("could not be resolved");
            assertThat(result.findings()).hasSize(2)
                    .allSatisfy(f -> assertThat(f.code()).isEqualTo("binding-not-evaluated"));
        }

        @Test
        @DisplayName("an expression whose resource type is not in the sample has nothing to look at, and passes, as in a rubric")
        void nothingToLookAt() {
            assertThat(only(test(fhirPath("cond", "Condition.code.exists()"))).outcome())
                    .isEqualTo(CheckTestOutcome.PASS);
        }
    }

    @Nested
    @DisplayName("the request's checks")
    class RequestChecks {

        @Test
        @DisplayName("results follow the request's order, not the ordinals, and disabled checks are left out but counted")
        void orderAndCounts() {
            CheckDto second = fhirPath("second", "Patient.gender.exists()");
            second.setOrdinal(1);
            CheckDto first = fhirPath("first", "Patient.birthDate.exists()");
            first.setOrdinal(0);
            CheckDto disabled = fhirPath("off", "Patient.gender.exists()");
            disabled.setEnabled(false);
            CheckDto erroring = fhirPath("given", "Patient.name.given.single() = 'Ann'");

            CheckTestResultDto result = test(second, disabled, first, erroring);

            assertThat(result.results()).extracting(CheckResult::checkId).containsExactly("second", "first", "given");
            assertThat(result.results()).extracting(CheckResult::outcome)
                    .containsExactly(CheckTestOutcome.PASS, CheckTestOutcome.FAIL, CheckTestOutcome.ERROR);
            assertThat(result.checkCounts()).isEqualTo(new CheckTestResultDto.CheckCounts(4, 1, 1, 0, 1, 1));
        }

        @Test
        @DisplayName("two checks that differ only in id are both run: a rubric refuses that, a test does not")
        void sameDefinitionTwice() {
            CheckTestResultDto result = test(fhirPath("chk-a", "Patient.gender.exists()"),
                    fhirPath("chk-b", "Patient.gender.exists()"));

            assertThat(result.results()).extracting(CheckResult::checkId).containsExactly("chk-a", "chk-b");
        }

        @Test
        @DisplayName("when every check is disabled nothing runs, the sample is not needed, and all are counted as disabled")
        void allDisabled() {
            CheckDto a = fhirPath("chk-a", "Patient.gender.exists()");
            a.setEnabled(false);
            CheckDto b = fhirPath("chk-b", "Patient.gender.exists()");
            b.setEnabled(false);

            CheckTestResultDto result = service("not json").test(List.of(a, b), POLICY, null, "corr-1");

            assertThat(result.results()).isEmpty();
            assertThat(result.checkCounts()).isEqualTo(new CheckTestResultDto.CheckCounts(2, 0, 0, 0, 0, 2));
            assertThat(result.correlationId()).isEqualTo("corr-1");
        }

        @Test
        @DisplayName("the correlation id is echoed back")
        void correlationId() {
            assertThat(service(SAMPLE).test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, "abc-123")
                    .correlationId()).isEqualTo("abc-123");
            assertThat(test(fhirPath("chk-a", "Patient.gender.exists()")).correlationId()).isNull();
        }

        @Test
        @DisplayName("nothing is saved and nothing is recorded as a dry run")
        void nothingSaved() {
            test(fhirPath("chk-a", "Patient.gender.exists()"), fhirPath("chk-b", "Patient.birthDate.exists()"));

            verifyNoInteractions(versionRepository, persister, resolver);
        }

        @Test
        @DisplayName("one INFO line sums the test up")
        void logsASummary(CapturedOutput output) {
            service(SAMPLE).test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, "corr-9");

            assertThat(output.getOut()).contains("Tested 1 check(s) against the rubric sample (correlation id corr-9): "
                    + "1 pass, 0 fail, 0 skipped, 0 error, 0 disabled");
        }
    }

    @Nested
    @DisplayName("category override")
    class CategoryOverride {

        @Test
        @DisplayName("is applied as in a dry run: an error a category makes an acceptable warning passes, and its finding shows the warning")
        void applied() {
            policyConfig.getCategoryOverride().setEnabled(true);
            Category category = new Category();
            category.setId("cat-a");
            category.setTitle("cat-a");
            category.setSeverity(CategorySeverity.WARNING);
            category.setAcceptable(true);
            category.setGuidance("guidance");
            doAnswer(invocation -> {
                List<Result> results = invocation.getArgument(0);
                results.forEach(r -> r.setCategories(List.of(category)));
                return null;
            }).when(categorizationService).categorizeSingleQuery(anyList());

            CheckResult result = only(test(check("temp", CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
                    Severity.ERROR, "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.severity()).isEqualTo(Severity.ERROR);
            assertThat(result.findings()).singleElement()
                    .satisfies(f -> assertThat(f.severity()).isEqualTo(Severity.WARNING));
        }

        @Test
        @DisplayName("when it is turned off, findings keep the check's severity")
        void off() {
            policyConfig.getCategoryOverride().setEnabled(false);

            CheckResult result = only(test(check("temp", CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY,
                    Severity.ERROR, "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.FAIL);
            verify(categorizationService, never()).categorize(anyList());
        }
    }

    @Nested
    @DisplayName("VALUESET in combinator mode")
    class Combinator {

        private CheckDto combinator(String matchMode, String children) {
            return check("chk-dx", CheckType.VALUESET, PiqiDimension.TERMINOLOGY, Severity.ERROR,
                    "{\"matchMode\":\"" + matchMode + "\",\"failureMessage\":\"No branch held\",\"checks\":[" + children + "]}");
        }

        private static final String FAILS_A = "{\"id\":\"chk-a\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"Patient.gender = 'male'\"}}";
        private static final String PASSES_B = "{\"id\":\"chk-b\",\"type\":\"FHIRPATH\",\"parameters\":{\"expression\":\"Patient.gender = 'female'\"}}";
        private static final String FAILS_C = "{\"id\":\"chk-c\",\"type\":\"COMPLETENESS\",\"parameters\":{\"expression\":\"Patient.birthDate.exists()\"}}";

        @Test
        @DisplayName("ANY: the parent's result is the executor's own, and every child is listed with its own result, "
                + "including one after the branch that satisfied ANY")
        void anyListsEveryChild() {
            CheckResult result = only(test(combinator("ANY", FAILS_A + "," + PASSES_B + "," + FAILS_C)));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.findings()).isEmpty();
            assertThat(result.children()).extracting(ChildResult::checkId).containsExactly("chk-a", "chk-b", "chk-c");
            assertThat(result.children()).extracting(ChildResult::type)
                    .containsExactly(CheckType.FHIRPATH, CheckType.FHIRPATH, CheckType.COMPLETENESS);
            assertThat(result.children()).extracting(ChildResult::outcome)
                    .containsExactly(CheckTestOutcome.FAIL, CheckTestOutcome.PASS, CheckTestOutcome.FAIL);
            assertThat(result.children().get(0).findings()).singleElement().satisfies(f -> {
                assertThat(f.location()).isEqualTo("Patient/p1");
                assertThat(f.severity()).isEqualTo(Severity.ERROR);
            });
            assertThat(result.children().get(1).findings()).isEmpty();
            assertThat(result.children()).allSatisfy(c -> assertThat(c.children()).isNull());
        }

        @Test
        @DisplayName("ALL: one failing child fails the parent with the combined finding, and each child shows its own")
        void allFails() {
            CheckResult result = only(test(combinator("ALL", PASSES_B + "," + FAILS_A)));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.FAIL);
            assertThat(result.findings()).singleElement().satisfies(f -> {
                assertThat(f.code()).isEqualTo("chk-dx");
                assertThat(f.message()).startsWith("No branch held");
            });
            assertThat(result.children()).extracting(ChildResult::outcome)
                    .containsExactly(CheckTestOutcome.PASS, CheckTestOutcome.FAIL);
        }

        @Test
        @DisplayName("children take the parent's severity unless they give their own, as the executor runs them")
        void childSeverity() {
            String warningChild = "{\"id\":\"chk-w\",\"type\":\"FHIRPATH\",\"severityOverride\":\"WARNING\","
                    + "\"parameters\":{\"expression\":\"Patient.gender = 'male'\"}}";

            CheckResult result = only(test(combinator("ALL", FAILS_A + "," + warningChild)));

            assertThat(result.children().get(0).findings().get(0).severity()).isEqualTo(Severity.ERROR);
            assertThat(result.children().get(0).outcome()).isEqualTo(CheckTestOutcome.FAIL);
            assertThat(result.children().get(1).findings().get(0).severity()).isEqualTo(Severity.WARNING);
            assertThat(result.children().get(1).outcome()).isEqualTo(CheckTestOutcome.PASS);
        }

        @Test
        @DisplayName("a child that is itself a combinator lists its own children")
        void nested() {
            String inner = "{\"id\":\"inner\",\"type\":\"VALUESET\",\"parameters\":{\"matchMode\":\"ALL\",\"checks\":["
                    + PASSES_B + "," + FAILS_C + "]}}";

            CheckResult result = only(test(combinator("ANY", FAILS_A + "," + inner)));

            assertThat(result.children()).extracting(ChildResult::checkId).containsExactly("chk-a", "inner");
            ChildResult innerResult = result.children().get(1);
            assertThat(innerResult.type()).isEqualTo(CheckType.VALUESET);
            assertThat(innerResult.children()).extracting(ChildResult::checkId).containsExactly("chk-b", "chk-c");
            assertThat(innerResult.children()).extracting(ChildResult::outcome)
                    .containsExactly(CheckTestOutcome.PASS, CheckTestOutcome.FAIL);
            assertThat(innerResult.children()).allSatisfy(c -> assertThat(c.children()).isNull());
        }

        @Test
        @DisplayName("a child that cannot be evaluated is SKIPPED")
        void childSkipped() {
            unresolvableValueSet();
            String vsChild = "{\"id\":\"chk-vs\",\"type\":\"VALUESET\",\"parameters\":{\"path\":\"Observation.code\","
                    + "\"valueSet\":\"http://x/vs\"}}";

            CheckResult result = only(test(combinator("ANY", vsChild + "," + FAILS_A)));

            assertThat(result.children()).extracting(ChildResult::outcome)
                    .containsExactly(CheckTestOutcome.SKIPPED, CheckTestOutcome.FAIL);
            assertThat(result.children().get(0).note()).contains("could not be resolved");
        }

        @Test
        @DisplayName("it scores as one check: its children are shown, not scored, and the combinator's weight counts")
        void scoredAsOneCheck() {
            CheckDto combinator = combinator("ALL", PASSES_B + "," + FAILS_A);
            combinator.setWeight(new BigDecimal("3"));

            CheckTestResultDto result = service(SAMPLE).test(List.of(combinator, fhirPath("chk-g", "Patient.gender.exists()")),
                    policy("{\"type\":\"piqi-check-score\"}"), null, null);

            assertThat(result.results().get(0).children()).hasSize(2);
            assertThat(result.score().getByCheck()).containsOnlyKeys("chk-dx", "chk-g");
            // the failing combinator weighs 3, the passing check 1: 1 of 4 points
            assertThat(result.score().getValueInPercentage()).isEqualByComparingTo("25.00");
        }

        @Test
        @DisplayName("a weight on a child is refused, as a save refuses it")
        void childWeightRefused() {
            CheckDto combinator = combinator("ALL",
                    PASSES_B.replace("{\"id\":\"chk-b\"", "{\"id\":\"chk-b\",\"weight\":2") + "," + FAILS_A);

            assertThatThrownBy(() -> service(SAMPLE).test(List.of(combinator), policy("{\"type\":\"piqi-check-score\"}"),
                    null, null))
                    .isInstanceOfSatisfying(InvalidRubricDefinitionException.class, e -> assertThat(e.getErrors())
                            .anySatisfy(error -> assertThat(error).contains("not allowed on a combinator child check")));
        }

        @Test
        @DisplayName("a VALUESET check in direct mode has no children")
        void directModeHasNoChildren() {
            IValidationSupport.CodeValidationResult ok = mock(IValidationSupport.CodeValidationResult.class);
            when(ok.isOk()).thenReturn(true);
            when(chain.validateCode(any(), any(), any(), any(), any(), eq("http://x/vs"))).thenReturn(ok);

            CheckResult result = only(test(check("chk-vs", CheckType.VALUESET, PiqiDimension.TERMINOLOGY,
                    Severity.ERROR, "{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}")));

            assertThat(result.outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(result.children()).isNull();
        }
    }

    @Nested
    @DisplayName("checks that break a rule are refused, and nothing is run")
    class Refused {

        private List<String> errorsFor(List<CheckDto> checks) {
            // a sample that cannot be used: had anything been run, the test would fail on it instead
            RubricCheckTestService service = service("not json");
            Throwable thrown = catchThrowable(() -> service.test(checks, POLICY, null, null));
            assertThat(thrown).isInstanceOf(InvalidRubricDefinitionException.class).hasMessage("Invalid checks");
            verify(custom, never()).execute(any(), any());
            return ((InvalidRubricDefinitionException) thrown).getErrors();
        }

        @Test
        @DisplayName("no checks, or none at all")
        void noChecks() {
            assertThat(errorsFor(List.of())).containsExactly("checks: at least one check is required");
            assertThat(errorsFor(null)).containsExactly("checks: at least one check is required");
        }

        @Test
        @DisplayName("more than maxChecks")
        void tooMany() {
            List<CheckDto> checks = new ArrayList<>();
            for (int i = 0; i <= MAX_CHECKS; i++) {
                checks.add(fhirPath("chk-c" + i, "Patient.gender.exists()"));
            }
            assertThat(errorsFor(checks)).containsExactly("checks: at most 5 checks are allowed (got 6)");
        }

        @Test
        @DisplayName("duplicate ids and duplicate ordinals")
        void duplicates() {
            CheckDto a = fhirPath("chk-a", "Patient.gender.exists()");
            a.setOrdinal(1);
            CheckDto b = fhirPath("chk-a", "Patient.birthDate.exists()");
            b.setOrdinal(1);

            assertThat(errorsFor(List.of(a, b)))
                    .containsExactly("checks[chk-a]: duplicate check id", "checks[chk-a]: duplicate ordinal 1");
        }

        @Test
        @DisplayName("an invalid FHIRPath, a missing expression, an unknown parameter and a dimension the type does not allow")
        void brokenChecks() {
            List<String> errors = errorsFor(List.of(
                    fhirPath("bad-path", "Patient.("),
                    check("no-expr", CheckType.COMPLETENESS, PiqiDimension.COMPLETENESS, Severity.ERROR, "{}"),
                    check("typo", CheckType.FHIRPATH, PiqiDimension.CONFORMANCE, Severity.ERROR,
                            "{\"expresion\":\"Patient.gender.exists()\"}"),
                    check("wrong-dim", CheckType.CURRENCY, PiqiDimension.PLAUSIBILITY, Severity.ERROR,
                            "{\"expression\":\"Patient.gender.exists()\"}")));

            assertThat(errors).anySatisfy(e -> assertThat(e).startsWith(
                    "checks[bad-path].parameters.expression: invalid FHIRPath expression"));
            assertThat(errors).contains(
                    "checks[no-expr]: COMPLETENESS requires parameters.expression",
                    "checks[typo].parameters: unknown property 'expresion'",
                    "checks[typo]: FHIRPATH requires parameters.expression",
                    "checks[wrong-dim]: type CURRENCY must use dimension CURRENCY, got PLAUSIBILITY");
        }

        @Test
        @DisplayName("a combinator child that breaks a rule")
        void brokenChild() {
            assertThat(errorsFor(List.of(check("chk-dx", CheckType.VALUESET, PiqiDimension.TERMINOLOGY, Severity.ERROR,
                    "{\"checks\":[{\"id\":\"chk-a\",\"type\":\"NOPE\"}]}"))))
                    .containsExactly("checks[chk-dx.checks[0]]: unknown type 'NOPE'");
        }

        @Test
        @DisplayName("a CUSTOM check whose plug-in is not there")
        void unknownPlugin() {
            assertThat(errorsFor(List.of(check("chk-x", CheckType.CUSTOM, PiqiDimension.PLAUSIBILITY, Severity.ERROR,
                    "{\"customCheckId\":\"missing\"}"))))
                    .containsExactly("checks[chk-x]: no CustomCheck plug-in found for customCheckId 'missing'");
        }

        @Test
        @DisplayName("a disabled check is held to the rules too")
        void disabledStillChecked() {
            CheckDto disabled = fhirPath("off", "Patient.(");
            disabled.setEnabled(false);

            assertThat(errorsFor(List.of(disabled))).singleElement()
                    .satisfies(e -> assertThat(e).startsWith("checks[off].parameters.expression: invalid FHIRPath"));
        }
    }

    @Nested
    @DisplayName("the sample")
    class Sample {

        @Test
        @DisplayName("parsed once and copied for each test: repeated tests give the same results")
        void reusedAcrossTests() {
            RubricCheckTestService service = service(SAMPLE);
            CheckDto check = fhirPath("gender", "Patient.gender.exists()");

            CheckTestResultDto first = service.test(List.of(check), POLICY, null, null);
            CheckTestResultDto second = service.test(List.of(check), POLICY, null, null);

            assertThat(second.results()).extracting(CheckResult::outcome)
                    .containsExactlyElementsOf(first.results().stream().map(CheckResult::outcome).toList());
            assertThat(second.checkCounts()).isEqualTo(first.checkCounts());
        }

        @Test
        @DisplayName("when as many tests as allowed are running, another is refused at once (503), not queued")
        void busyIsRefused() throws Exception {
            java.util.concurrent.CountDownLatch inSample = new java.util.concurrent.CountDownLatch(1);
            java.util.concurrent.CountDownLatch release = new java.util.concurrent.CountDownLatch(1);
            RubricSampleService samples = mock(RubricSampleService.class);
            when(samples.get()).thenAnswer(i -> {
                inSample.countDown();
                release.await(10, java.util.concurrent.TimeUnit.SECONDS);
                return new RubricSampleService.Sample(SAMPLE, "sha");
            });
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper, 1, 30);
            List<CheckDto> checks = List.of(fhirPath("chk-a", "Patient.gender.exists()"));
            var running = java.util.concurrent.CompletableFuture.supplyAsync(() -> service.test(checks, POLICY, null, null));
            try {
                assertThat(inSample.await(10, java.util.concurrent.TimeUnit.SECONDS)).isTrue();

                assertThatThrownBy(() -> service.test(checks, POLICY, null, null))
                        .isInstanceOf(RubricCheckTestBusyException.class)
                        .hasMessageContaining("try again");
            } finally {
                release.countDown();
            }
            assertThat(running.get(10, java.util.concurrent.TimeUnit.SECONDS).results()).hasSize(1);
            service.shutdown();
        }

        @Test
        @DisplayName("a test that runs past the timeout is answered 503")
        void timeoutIsRefused() {
            java.util.concurrent.CountDownLatch release = new java.util.concurrent.CountDownLatch(1);
            RubricSampleService samples = mock(RubricSampleService.class);
            when(samples.get()).thenAnswer(i -> {
                release.await(10, java.util.concurrent.TimeUnit.SECONDS);
                return new RubricSampleService.Sample(SAMPLE, "sha");
            });
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper, 1, 1);
            try {
                assertThatThrownBy(() -> service.test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, null))
                        .isInstanceOf(RubricCheckTestBusyException.class)
                        .hasMessageContaining("did not finish within 1 seconds");
            } finally {
                release.countDown();
                service.shutdown();
            }
        }

        @Test
        @DisplayName("runs on a thread whose further work goes to the tests' own pool, not the pipeline's")
        void staysOffThePipelinesPools() {
            ExecutorService pipeline = Executors.newSingleThreadExecutor(r -> new Thread(r, "pipeline"));
            ExecutorService tests = Executors.newSingleThreadExecutor(r -> new Thread(r, "tests"));
            TestChecksRoutingExecutor routed = new TestChecksRoutingExecutor(pipeline, tests);
            AtomicReference<String> usedBy = new AtomicReference<>();
            RubricSampleService samples = mock(RubricSampleService.class);
            when(samples.get()).thenAnswer(i -> {
                usedBy.set(routed.submit(() -> Thread.currentThread().getName()).get());
                return new RubricSampleService.Sample(SAMPLE, "sha");
            });
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper, 1, 30);
            try {
                service.test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, null);

                assertThat(usedBy.get()).isEqualTo("tests");
            } finally {
                service.shutdown();
                pipeline.shutdownNow();
                tests.shutdownNow();
            }
        }

        @Test
        @DisplayName("a request that breaks a rule is refused (400) before any thread is taken")
        void invalidIsRefusedFirst() {
            RubricSampleService samples = mock(RubricSampleService.class);
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper, 1, 30);

            assertThatThrownBy(() -> service.test(List.of(), POLICY, null, null))
                    .isInstanceOf(InvalidRubricDefinitionException.class);
            verifyNoInteractions(samples);
            service.shutdown();
        }

        @Test
        @DisplayName("when it is not available, the test cannot run: unavailable (503), as GET $samples answers")
        void unavailable() {
            RubricSampleService samples = mock(RubricSampleService.class);
            when(samples.get()).thenThrow(new RubricSampleUnavailableException());
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper);

            assertThatThrownBy(() -> service.test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, null))
                    .isInstanceOf(RubricSampleUnavailableException.class)
                    .hasMessage("Sample is unavailable");
        }

        @ParameterizedTest
        @ValueSource(strings = {
                "{\"name\":\"Confidential Person\",\"ssn\":\"999-01-2345\"}",
                "{\"resourceType\":\"NotAThing\",\"note\":\"Confidential Person\"}",
                "[\"Confidential Person\"]"})
        @DisplayName("when it is JSON but not FHIR, the test cannot run, and the error does not quote it")
        void notFhir(String sample) {
            assertThatThrownBy(() -> service(sample).test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, null, null))
                    .isInstanceOf(IllegalStateException.class)
                    .hasMessageStartingWith("The rubric sample is not FHIR that can be parsed (")
                    .hasMessageNotContaining("Confidential")
                    .hasNoCause();
        }

        @Test
        @DisplayName("the bundled sample parses and checks run against it")
        void bundledSample() {
            RubricSampleService samples = new RubricSampleService(objectMapper, "", RubricSampleService.DEFAULT_MAX_BYTES,
                    RubricSampleServiceTest.DEFAULT_SAMPLE);
            RubricCheckTestService service = new RubricCheckTestService(
                    definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper);

            CheckTestResultDto result = service.test(List.of(
                    fhirPath("patient", "Bundle.entry.resource.ofType(Patient).exists()"),
                    fhirPath("encounter", "Encounter.status.exists()")), POLICY, null, null);

            assertThat(result.results()).extracting(CheckResult::outcome)
                    .containsExactly(CheckTestOutcome.PASS, CheckTestOutcome.PASS);
        }
    }

    @Nested
    @DisplayName("the scoring policy sent scores the checks that ran, as a dry run scores a rubric")
    class Scoring {

        // passes against the sample (its patient has a gender)
        private final CheckDto gender = fhirPath("gender", "Patient.gender.exists()");

        // fails against the sample: obs-2 is 45
        private CheckDto temperature() {
            return check("temp", CheckType.PLAUSIBILITY, PiqiDimension.PLAUSIBILITY, Severity.ERROR,
                    "{\"expression\":\"Observation.value.ofType(Quantity).value < 43\"}");
        }

        private CheckTestResultDto score(String policy, CheckDto... checks) {
            return service(SAMPLE).test(List.of(checks), policy(policy), null, null);
        }

        @Test
        @DisplayName("piqi-dimension-status worst-of: each dimension's worst check, then the worst dimension")
        void dimensionStatus() {
            CheckTestResultDto result = test(gender, temperature());

            assertThat(result.status()).isEqualTo(RubricResultStatus.UNACCEPTABLE);
            assertThat(result.scoringPolicyType()).isEqualTo(ScoringPolicyType.PIQI_DIMENSION_SCORECARD);
            assertThat(result.scoringPolicyRollup()).isEqualTo(RollupStrategy.WORST_OF);
            assertThat(result.score().getInterpretation()).isEqualTo(RubricResultStatus.UNACCEPTABLE);
            assertThat(result.score().getByDimension()).containsExactly(
                    entry(PiqiDimension.CONFORMANCE, RubricResultStatus.ACCEPTABLE),
                    entry(PiqiDimension.PLAUSIBILITY, RubricResultStatus.UNACCEPTABLE));
            assertThat(result.score().getByCheck()).isNull();
            assertThat(result.score().getValueInPercentage()).isNull();
            assertThat(result.summary().getErrorCount()).isEqualTo(1);
            assertThat(result.summary().getWarningCount()).isZero();
        }

        @Test
        @DisplayName("one check is scored on its own")
        void oneCheck() {
            assertThat(test(gender).status()).isEqualTo(RubricResultStatus.ACCEPTABLE);
            assertThat(test(temperature()).status()).isEqualTo(RubricResultStatus.UNACCEPTABLE);
        }

        @Test
        @DisplayName("the rollup decides: best-of passes when one dimension does")
        void bestOf() {
            CheckTestResultDto result = score("{\"type\":\"piqi-dimension-status\",\"rollup\":\"best-of\"}",
                    gender, temperature());

            assertThat(result.status()).isEqualTo(RubricResultStatus.ACCEPTABLE);
            assertThat(result.scoringPolicyRollup()).isEqualTo(RollupStrategy.BEST_OF);
        }

        @Test
        @DisplayName("piqi-check-status: one status per top-level check")
        void checkStatus() {
            CheckTestResultDto result = score("{\"type\":\"piqi-check-status\",\"rollup\":\"worst-of\"}",
                    gender, temperature());

            assertThat(result.scoringPolicyType()).isEqualTo(ScoringPolicyType.PIQI_CHECK_SCORECARD);
            assertThat(result.score().getByCheck()).containsExactly(
                    entry("gender", RubricResultStatus.ACCEPTABLE), entry("temp", RubricResultStatus.UNACCEPTABLE));
            assertThat(result.score().getByDimension()).isNull();
        }

        @Test
        @DisplayName("piqi-pass-fail: one verdict, and no rollup reported")
        void passFail() {
            CheckTestResultDto result = score("{\"type\":\"piqi-pass-fail\"}", gender, temperature());

            assertThat(result.status()).isEqualTo(RubricResultStatus.UNACCEPTABLE);
            assertThat(result.scoringPolicyType()).isEqualTo(ScoringPolicyType.PIQI_PASS_FAIL);
            assertThat(result.scoringPolicyRollup()).isNull();
        }

        @Test
        @DisplayName("piqi-check-score: the weights sent count, and the thresholds sent decide the verdict")
        void numericWithWeightsAndThresholds() {
            CheckDto heavy = fhirPath("gender", "Patient.gender.exists()");
            heavy.setWeight(new BigDecimal("3"));
            CheckDto light = temperature();
            light.setWeight(BigDecimal.ONE);

            // 3 of 4 points: 75.00
            CheckTestResultDto withDefaults = score("{\"type\":\"piqi-check-score\"}", heavy, light);
            CheckTestResultDto withThresholds = score("""
                    {"type":"piqi-check-score","thresholds":{"acceptable":70,"acceptableWithWarnings":50}}""",
                    heavy, light);

            assertThat(withDefaults.score().getValueInPercentage()).isEqualByComparingTo("75.00");
            assertThat(withDefaults.status()).isEqualTo(RubricResultStatus.ACCEPTABLE_WITH_WARNINGS);
            assertThat(withDefaults.scoringPolicyRollup()).isNull();
            assertThat(withDefaults.score().getBreakdown()).extracting(ScoreBreakdownEntryDto::getCheckId)
                    .containsExactly("temp", "gender");
            assertThat(withThresholds.score().getValueInPercentage()).isEqualByComparingTo("75.00");
            assertThat(withThresholds.status()).isEqualTo(RubricResultStatus.ACCEPTABLE);
        }

        @Test
        @DisplayName("disabled checks are not scored")
        void disabledNotScored() {
            CheckDto off = temperature().toBuilder().enabled(false).build();

            assertThat(test(gender, off).status()).isEqualTo(RubricResultStatus.ACCEPTABLE);
        }

        @Test
        @DisplayName("when no check ran there is nothing to score: the scoring fields are left out")
        void nothingRan() {
            CheckTestResultDto result = test(gender.toBuilder().enabled(false).build());

            assertThat(result.status()).isNull();
            assertThat(result.scoringPolicyType()).isNull();
            assertThat(result.score()).isNull();
            assertThat(result.summary()).isNull();
        }

        @Test
        @DisplayName("the summary line gives the verdict")
        void logged(CapturedOutput output) {
            service(SAMPLE).test(List.of(temperature()), POLICY, null, "corr-s");

            assertThat(output.getOut()).contains("(correlation id corr-s)").contains("; scored UNACCEPTABLE");
        }
    }

    @Nested
    @DisplayName("the scoring policy and weights are held to a save's rules")
    class PolicyRules {

        private List<String> errorsOf(JsonNode policy, CheckDto... checks) {
            Throwable thrown = catchThrowable(() -> service(SAMPLE).test(List.of(checks), policy, null, null));
            assertThat(thrown).isInstanceOf(InvalidRubricDefinitionException.class).hasMessage("Invalid checks");
            return ((InvalidRubricDefinitionException) thrown).getErrors();
        }

        @Test
        @DisplayName("it is required, and its errors are listed with the checks' errors")
        void required() {
            CheckDto noSeverity = fhirPath("chk-a", "Patient.exists()").toBuilder().severityOverride(null).build();

            assertThat(errorsOf(null, noSeverity))
                    .contains("checks[chk-a]: severityOverride is required", "scoringPolicy: is required");
        }

        @Test
        @DisplayName("an empty request lists both: no checks and no policy")
        void noChecksNoPolicy() {
            assertThat(errorsOf(null))
                    .containsExactly("checks: at least one check is required", "scoringPolicy: is required");
        }

        @ParameterizedTest
        @ValueSource(strings = {
                "{\"type\":\"piqi-dimension-status\"}",
                "{\"type\":\"nope\",\"rollup\":\"worst-of\"}",
                "{\"type\":\"piqi-pass-fail\",\"rollup\":\"worst-of\"}",
                "{\"type\":\"piqi-check-score\",\"rollup\":\"worst-of\"}",
                "{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":120}}",
                "{\"type\":\"piqi-check-score\",\"thresholds\":{\"acceptable\":60,\"acceptableWithWarnings\":80}}",
                "{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\",\"warningCredit\":0.5}",
                "{\"type\":\"piqi-dimension-status\",\"rollup\":\"worst-of\",\"extra\":1}",
                "\"piqi-dimension-status\""})
        @DisplayName("a policy a save refuses is refused, and nothing runs")
        void refused(String policy) {
            assertThat(errorsOf(policy(policy), fhirPath("chk-a", "Patient.exists()")))
                    .anySatisfy(e -> assertThat(e).contains("scoringPolicy"));
            verifyNoInteractions(versionRepository, persister);
        }

        @Test
        @DisplayName("a weight is refused with a status policy")
        void weightNeedsNumericPolicy() {
            CheckDto weighted = fhirPath("chk-a", "Patient.exists()");
            weighted.setWeight(new BigDecimal("2"));

            assertThat(errorsOf(POLICY, weighted)).containsExactly(ScoringPolicyValidator.NUMERIC_FIELD_NOT_ALLOWED
                    + ": checks[chk-a].weight: allowed only for the numeric scoring policy types, not piqi-dimension-status");
        }

        @ParameterizedTest
        @ValueSource(strings = {"2.5", "0", "-3", "101"})
        @DisplayName("a weight that is not a whole number from 1 to 100 is refused with a numeric policy")
        void weightRange(String weight) {
            CheckDto weighted = fhirPath("chk-a", "Patient.exists()");
            weighted.setWeight(new BigDecimal(weight));

            assertThat(errorsOf(policy("{\"type\":\"piqi-check-score\"}"), weighted)).singleElement().asString()
                    .startsWith(ScoringPolicyValidator.NUMERIC_VALUE_INVALID + ": checks[chk-a].weight: must be a whole number");
        }
    }

    @Nested
    @DisplayName("a resource sent in place of the sample")
    class SentResource {

        // the sample's patient is female; this one is male
        private static final String MALE_PATIENT_BUNDLE_YAML = """
                resourceType: Bundle
                type: collection
                entry:
                  - resource: {resourceType: Patient, id: p9, gender: male}
                """;

        private final RubricSampleService samples = mock(RubricSampleService.class);
        private final RubricCheckTestService service = new RubricCheckTestService(
                definitionValidator, executionService, samples, INPUT_READER, envelopeAssembler, objectMapper);

        @Test
        @DisplayName("the checks run against it, not the sample, which is not read")
        void runsAgainstIt() {
            CheckDto male = fhirPath("male", "Patient.gender = 'male'");

            CheckTestResultDto result = service.test(List.of(male), POLICY, MALE_PATIENT_BUNDLE_YAML, null);

            assertThat(only(result).outcome()).isEqualTo(CheckTestOutcome.PASS);
            assertThat(only(test(male)).outcome()).isEqualTo(CheckTestOutcome.FAIL);
            verifyNoInteractions(samples);
        }

        @Test
        @DisplayName("as JSON, and any resource type, not only a Bundle")
        void jsonResource() {
            CheckTestResultDto result = service.test(List.of(fhirPath("male", "Patient.gender = 'male'"),
                    fhirPath("born", "Patient.birthDate.exists()")),
                    POLICY, "{\"resourceType\":\"Patient\",\"id\":\"p9\",\"gender\":\"male\"}", null);

            assertThat(result.results()).extracting(CheckResult::outcome)
                    .containsExactly(CheckTestOutcome.PASS, CheckTestOutcome.FAIL);
            verifyNoInteractions(samples);
        }

        @Test
        @DisplayName("one that cannot be used is refused (400) even when no check is enabled")
        void refusedEvenWhenNothingRuns() {
            CheckDto disabled = fhirPath("chk-a", "Patient.gender.exists()").toBuilder().enabled(false).build();

            assertThatThrownBy(() -> service.test(List.of(disabled), POLICY, "resourceType: [", null))
                    .isInstanceOf(InvalidRubricRequestException.class)
                    .hasMessage(CheckTestInputReader.INVALID_BUNDLE);
        }

        @Test
        @DisplayName("checks that break a rule are refused before it is read")
        void checksFirst() {
            assertThatThrownBy(() -> service.test(List.of(), POLICY, "resourceType: [", null))
                    .isInstanceOf(InvalidRubricDefinitionException.class);
        }

        @Test
        @DisplayName("the summary line says the checks ran against the resource sent")
        void logsIt(CapturedOutput output) {
            service.test(List.of(fhirPath("chk-a", "Patient.gender.exists()")), POLICY, MALE_PATIENT_BUNDLE_YAML, "corr-7");

            assertThat(output.getOut()).contains("Tested 1 check(s) against the resource sent (correlation id corr-7): "
                    + "1 pass, 0 fail, 0 skipped, 0 error, 0 disabled");
        }
    }

    // every code in the sample is checked against a value set that cannot be resolved
    private void unresolvableValueSet() {
        IValidationSupport.CodeValidationResult notFound = mock(IValidationSupport.CodeValidationResult.class);
        when(notFound.isOk()).thenReturn(false);
        when(notFound.getMessage()).thenReturn("Value set http://x/vs could not be resolved");
        when(notFound.getCodeValidationIssues()).thenReturn(List.of(
                new IValidationSupport.CodeValidationIssue("x", IValidationSupport.IssueSeverity.ERROR,
                        IValidationSupport.CodeValidationIssueCode.NOT_FOUND,
                        IValidationSupport.CodeValidationIssueCoding.NOT_FOUND)));
        when(chain.validateCode(any(), any(), any(), any(), any(), eq("http://x/vs"))).thenReturn(notFound);
    }
}
