package com.lantanagroup.link.validation.services.execution.executors;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.ConceptValidationOptions;
import ca.uhn.fhir.context.support.DefaultProfileValidationSupport;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.context.support.ValidationSupportContext;
import ca.uhn.fhir.fhirpath.IFhirPath;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.models.ExecutionContext;
import com.lantanagroup.link.validation.models.RawFinding;
import com.lantanagroup.link.validation.services.execution.CheckExecutor;
import com.lantanagroup.link.validation.services.execution.CodeLookupWarmer;
import com.lantanagroup.link.validation.services.execution.ThreadLocalFhirPath;
import com.lantanagroup.link.validation.services.execution.spi.CustomCheck;
import com.lantanagroup.link.validation.services.execution.spi.FutureDateCustomCheck;
import com.lantanagroup.link.validation.services.execution.spi.NumericRangeCustomCheck;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.instance.model.api.IBase;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.hl7.fhir.r4.model.Condition;
import org.hl7.fhir.r4.model.DateTimeType;
import org.hl7.fhir.r4.model.Observation;
import org.hl7.fhir.r4.model.Patient;
import org.hl7.fhir.r4.model.Quantity;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.Timeout;

import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicInteger;

import static org.assertj.core.api.Assertions.assertThat;

/** The checks give the same findings, in the same order, however many codes are looked up at once. */
@Timeout(120)
class ParallelLookupParityTest {

    private static final FhirContext FHIR = FhirContext.forR4();
    private static final IFhirPath FHIR_PATH = new ThreadLocalFhirPath(FHIR);
    private static final String SYSTEM = "http://x/cs";

    private final ExecutorService pool = Executors.newFixedThreadPool(4);
    private final ObjectMapper mapper = new ObjectMapper();

    @AfterEach
    void stopPool() {
        pool.shutdownNow();
    }

    /** Stands in for a terminology server: by the code's number it is valid, invalid, unanswered or an error. */
    private static final class Server implements IValidationSupport {
        final AtomicInteger calls = new AtomicInteger();

        @Override
        public FhirContext getFhirContext() {
            return FHIR;
        }

        @Override
        public boolean isCodeSystemSupported(ValidationSupportContext context, String system) {
            return SYSTEM.equals(system);
        }

        @Override
        public boolean isValueSetSupported(ValidationSupportContext context, String url) {
            return true;
        }

        @Override
        public CodeValidationResult validateCode(ValidationSupportContext context, ConceptValidationOptions options,
                                                 String system, String code, String display, String valueSet) {
            calls.incrementAndGet();
            int number = Integer.parseInt(code.substring(1));
            if (number % 5 == 4) {
                throw new IllegalStateException("no answer for " + code);
            }
            if (number % 5 == 3) {
                return null;
            }
            return number % 5 == 0
                    ? new CodeValidationResult().setCode(code).setDisplay(display)
                    : new CodeValidationResult().setSeverity(IssueSeverity.ERROR)
                    .setMessage("Unknown code " + code + " with display " + display);
        }
    }

    private static List<IBaseResource> entries() {
        List<IBaseResource> entries = new ArrayList<>();
        for (int i = 0; i < 60; i++) {
            Observation observation = new Observation();
            observation.setId("o" + i);
            observation.getCode().addCoding().setSystem(SYSTEM).setCode("c" + i % 23).setDisplay(i % 2 == 0 ? "A" : null);
            observation.getCode().addCoding().setSystem("http://x/unknown").setCode("c" + i % 7);
            observation.setValue(new Quantity(i));
            observation.setEffective(new DateTimeType(i % 3 == 0 ? "2999-01-01" : "2001-01-01"));
            entries.add(observation);
            Condition condition = new Condition();
            condition.setId("c" + i);
            condition.getCode().addCoding().setSystem(SYSTEM).setCode("c" + i % 11);
            entries.add(condition);
        }
        return entries;
    }

    private List<RawFinding> run(CheckType type, String params, int parallelism, Server server) {
        ValidationSupportChain chain = new ValidationSupportChain(new DefaultProfileValidationSupport(FHIR), server);
        CodeLookupWarmer warmer = new CodeLookupWarmer(chain, pool, parallelism);
        CheckExecutor executor = type == CheckType.TERMINOLOGY
                ? new TerminologyCheckExecutor(FHIR, chain, mapper, warmer)
                : new ValueSetCheckExecutor(FHIR_PATH, chain, mapper, null, warmer);
        return executor.execute(check(type, params), context(entries()));
    }

    private static RubricCheck check(CheckType type, String params) {
        return RubricCheck.builder().checkLocalId("check").type(type).dimension(PiqiDimension.TERMINOLOGY)
                .parametersJson(params).build();
    }

    private static ExecutionContext context(List<IBaseResource> entries) {
        return ExecutionContext.builder().resource(entries.get(0)).bundleEntries(entries).build();
    }

    @Test
    void terminologyAndValueSetFindingsAreTheSame() {
        String[][] checks = {
                {"TERMINOLOGY", "{}"},
                {"TERMINOLOGY", "{\"valueSetWhitelistRegex\":\"http://x/unk.*\"}"},
                {"VALUESET", "{\"path\":\"Observation.code\",\"valueSet\":\"http://x/vs\"}"},
                {"VALUESET", "{\"path\":\"code.coding.code\",\"valueSet\":\"http://x/vs\",\"system\":\"http://x/cs\"}"}};
        for (int i = 0; i < 40; i++) {
            String[] check = checks[i % checks.length];
            Server one = new Server();
            Server four = new Server();
            List<RawFinding> sequential = run(CheckType.valueOf(check[0]), check[1], 1, one);
            List<RawFinding> parallel = run(CheckType.valueOf(check[0]), check[1], 4, four);

            assertThat(sequential).isNotEmpty();
            assertThat(parallel).usingRecursiveFieldByFieldElementComparator().isEqualTo(sequential);
            assertThat(four.calls.get()).as("calls to the server").isEqualTo(one.calls.get());
        }
    }

    @Test
    void customChecksNarrowedToOneTypeFindTheSameAsOnEveryEntry() {
        for (String path : List.of("Observation.value", "Observation.value.value",
                "Observation.value.ofType(Quantity).value", "Observation.effective", "Observation.code.count()",
                "Observation.component.count()", "value", "Observation.value.value + 1")) {
            for (CustomCheck custom : List.of(new NumericRangeCustomCheck(FHIR_PATH, mapper),
                    new FutureDateCustomCheck(FHIR_PATH, mapper))) {
                String params = "{\"path\":\"" + path + "\",\"min\":10,\"max\":40}";
                // each entry in a context of its own, which is never narrowed, against the whole list at once
                List<RawFinding> oneByOne = new ArrayList<>();
                for (IBaseResource entry : entries()) {
                    ExecutionContext single = ExecutionContext.builder().resource(entry).build();
                    oneByOne.addAll(custom.run(check(CheckType.CUSTOM, params), single));
                }
                assertThat(custom.run(check(CheckType.CUSTOM, params), context(entries())))
                        .as(custom.id() + " " + path)
                        .usingRecursiveFieldByFieldElementComparator().isEqualTo(oneByOne);
            }
        }
    }

    @Test
    void aPathTiedToOneTypeGivesNothingOnAnyOther() {
        Patient patient = new Patient();
        patient.setActive(true).addName().setFamily("F").addGiven("G");
        patient.addExtension("http://x/e", new Quantity(1));
        List<IBaseResource> others = List.of(patient, new Condition(), new Patient());
        for (String path : List.of("Observation.code", "Observation.code.coding[0].code",
                "Observation.code.coding.where(system = 'a)b' and code.exists()).code",
                "Observation.extension('http://x/e').value", "Observation.component.first().value.ofType(Quantity)",
                "Observation.subject.resolve().name", "Observation.component.skip(1).take(2).tail().last().value.as(Quantity)")) {
            assertThat(ExpressionTargets.typeSelectedFromExclusively(path)).as(path).isEqualTo("Observation");
            for (IBaseResource other : others) {
                assertThat(FHIR_PATH.evaluate(other, path, IBase.class)).as(path + " on " + other.fhirType()).isEmpty();
            }
        }
        for (String path : List.of("Observation.code.count()", "Observation.code.exists()", "Observation.code.empty()",
                "Observation.code | Condition.code", "Observation.status = 'final' or true", "Observation.value + 1",
                "(Observation.value)", "code", "Resource.id", "Observation.code.where(text = 'x'",
                "Observation.code.coding[%index]", "Observation.code.iif(true, 1)", "Observation.")) {
            assertThat(ExpressionTargets.typeSelectedFromExclusively(path)).as(path).isNull();
        }
    }
}
