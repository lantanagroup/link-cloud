package com.lantanagroup.link.validation.hapi;

import ca.uhn.fhir.context.support.IValidationSupport;
import org.hl7.fhir.common.hapi.validation.validator.WorkerContextValidationSupportAdapter;

import java.util.HashMap;
import java.util.Map;

/** Keeps the FHIRPath engine's profile index, which HAPI rebuilds each time. One per thread: it is not thread-safe. */
public class AnalysisCachingWorkerContext extends WorkerContextValidationSupportAdapter {

    private final ThreadLocal<Map<Class<?>, Object>> analyses = ThreadLocal.withInitial(HashMap::new);

    public AnalysisCachingWorkerContext(IValidationSupport validationSupport) {
        super(validationSupport);
    }

    @Override
    @SuppressWarnings("rawtypes")
    public void storeAnalysis(Class type, Object analysis) {
        analyses.get().put(type, analysis);
    }

    @Override
    @SuppressWarnings("rawtypes")
    public Object retrieveAnalysis(Class type) {
        return analyses.get().get(type);
    }
}
