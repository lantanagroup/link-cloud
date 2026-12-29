package com.lantanagroup.link.validation.hapi;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.context.support.DefaultProfileValidationSupport;
import ca.uhn.fhir.context.support.IValidationSupport;
import ca.uhn.fhir.validation.FhirValidator;
import org.hl7.fhir.common.hapi.validation.support.CommonCodeSystemsTerminologyService;
import org.hl7.fhir.common.hapi.validation.support.InMemoryTerminologyServerValidationSupport;
import org.hl7.fhir.common.hapi.validation.support.ValidationSupportChain;
import org.hl7.fhir.common.hapi.validation.validator.FhirInstanceValidator;
import org.hl7.fhir.r4.model.Coding;
import org.hl7.fhir.r4.model.DateTimeType;
import org.hl7.fhir.r4.model.Observation;
import org.hl7.fhir.r4.model.Period;
import org.hl7.fhir.r5.fhirpath.FHIRPathEngine;
import org.junit.jupiter.api.Test;

import java.util.List;
import java.util.concurrent.atomic.AtomicReference;

import static org.junit.jupiter.api.Assertions.*;

class AnalysisCachingWorkerContextTest {

    private static final FhirContext FHIR = FhirContext.forR4Cached();

    private static IValidationSupport support() {
        return new ValidationSupportChain(new DefaultProfileValidationSupport(FHIR),
                new CommonCodeSystemsTerminologyService(FHIR), new InMemoryTerminologyServerValidationSupport(FHIR));
    }

    @Test
    void theIndexIsBuiltOnceForAllEnginesOfAThread() {
        AnalysisCachingWorkerContext context = new AnalysisCachingWorkerContext(support());
        assertNull(context.retrieveAnalysis(FHIRPathEngine.class));

        new FHIRPathEngine(context);
        Object first = context.retrieveAnalysis(FHIRPathEngine.class);
        new FHIRPathEngine(context);

        assertNotNull(first, "HL7's engine no longer stores its index, so this class has no effect");
        assertSame(first, context.retrieveAnalysis(FHIRPathEngine.class));
    }

    @Test
    void anotherThreadGetsItsOwnIndex() throws Exception {
        AnalysisCachingWorkerContext context = new AnalysisCachingWorkerContext(support());
        new FHIRPathEngine(context);

        AtomicReference<Object> seen = new AtomicReference<>("not run");
        Thread other = new Thread(() -> seen.set(context.retrieveAnalysis(FHIRPathEngine.class)));
        other.start();
        other.join();

        assertNull(seen.get());
    }

    @Test
    void findingsAreTheSameAsWithHapisOwnContext() {
        Observation observation = new Observation();
        observation.getCode().addCoding(new Coding("http://loinc.org", "1234-5", null));
        observation.setEffective(new Period()
                .setStartElement(new DateTimeType("2026-02-01")).setEndElement(new DateTimeType("2026-01-01")));
        observation.addReferenceRange();

        List<String> own = findings(observation, false);

        assertFalse(own.isEmpty());
        assertEquals(own, findings(observation, true));
    }

    private static List<String> findings(Observation observation, boolean cached) {
        IValidationSupport support = support();
        FhirInstanceValidator module = new FhirInstanceValidator(support);
        if (cached) {
            module.setWrappedWorkerContext(support, new AnalysisCachingWorkerContext(support));
        }
        FhirValidator validator = FHIR.newValidator().registerValidatorModule(module);
        validator.validateWithResult(observation);
        return validator.validateWithResult(observation).getMessages().stream()
                .map(m -> m.getSeverity() + "|" + m.getLocationString() + "|" + m.getMessage()).sorted().toList();
    }
}
