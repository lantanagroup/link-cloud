package com.lantanagroup.link.measureeval.services;

import com.fasterxml.jackson.annotation.JsonPropertyOrder;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.measureeval.configs.EvaluationMeasurementSettings;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.shared.utils.DiagnosticNames;
import com.sun.management.ThreadMXBean;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.MeasureReport;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.stereotype.Component;

import java.lang.management.ManagementFactory;
import java.util.concurrent.atomic.AtomicLong;
import java.util.function.Supplier;

/**
 * Logs the time and memory of each evaluation, when switched on. MeasureEvalFirely has a class of the same name that
 * measures the same section of its work.
 */
@Component
public class EvaluationMeasurement {
    /** Starts the log message, followed by the record as JSON. */
    static final String MARKER = "EVALUATION_MEASUREMENT";
    private static final String SERVICE = "MeasureEval";
    private static final Logger logger = LoggerFactory.getLogger(EvaluationMeasurement.class);

    private final EvaluationMeasurementSettings settings;
    private final ObjectMapper objectMapper = new ObjectMapper();
    private final ThreadMXBean threads = (ThreadMXBean) ManagementFactory.getThreadMXBean();
    private final AtomicLong sequence = new AtomicLong();

    public EvaluationMeasurement(EvaluationMeasurementSettings settings) {
        this.settings = settings;
    }

    /**
     * Runs the evaluation, and measures it when that is switched on.
     *
     * @param evaluate the evaluation alone, without loading the measure or storing the result
     * @param phase    the phase the evaluation belongs to; null, which is a repeated evaluation, is not measured
     */
    public MeasureReport run(Supplier<MeasureReport> evaluate, String phase, PatientReportingEvaluationStatus status,
                             String reportType, Bundle bundle) {
        if (!settings.enabled() || phase == null) {
            return evaluate.get();
        }

        int inputResources = bundle.getEntry().size();
        long allocatedBefore = threads.getCurrentThreadAllocatedBytes();
        long started = System.nanoTime();
        MeasureReport report = evaluate.get();
        long duration = System.nanoTime() - started;
        long allocated = threads.getCurrentThreadAllocatedBytes() - allocatedBefore;

        long number = sequence.incrementAndGet();
        log(new Measurement(
                settings.runId(),
                SERVICE,
                status.getFacilityId(),
                status.getPatientId(),
                DiagnosticNames.normalizePhase(phase),
                reportType,
                number,
                number <= settings.warmupEvaluations(),
                duration / 1000,
                allocated,
                PatientStatusBundler.getParseNanos(bundle) / 1000,
                inputResources,
                report.getContained().size(),
                countInitialPopulation(report)));
        return report;
    }

    // JSON escapes line breaks, so an ID cannot forge a log entry.
    private void log(Measurement measurement) {
        try {
            logger.info("{} {}", MARKER, objectMapper.writeValueAsString(measurement));
        } catch (JsonProcessingException e) {
            logger.error("Could not write an evaluation measurement", e);
        }
    }

    private static int countInitialPopulation(MeasureReport report) {
        return report.getGroup().stream()
                .flatMap(group -> group.getPopulation().stream())
                .filter(population -> population.getCode().hasCoding(
                        "http://terminology.hl7.org/CodeSystem/measure-population", "initial-population"))
                .mapToInt(MeasureReport.MeasureReportGroupPopulationComponent::getCount)
                .sum();
    }

    /**
     * What one evaluation cost. MeasureEvalFirely writes the same fields: change them in both, and in
     * DotNet/ServiceTests/Resources/Contracts/evaluation-measurement.json.
     *
     * @param sequence       the number of the evaluation since the service started, from 1
     * @param durationMicros from the parsed resources to the finished MeasureReport
     * @param allocatedBytes memory allocated in that time, whether or not it was released again
     * @param parseMicros    parsing the resources from JSON, which the duration does not contain
     */
    @JsonPropertyOrder({"runId", "service", "facilityId", "patientId", "phase", "reportType", "sequence", "warmup",
            "durationMicros", "allocatedBytes", "parseMicros", "inputResources", "outputResources",
            "initialPopulationCount"})
    record Measurement(
            String runId,
            String service,
            String facilityId,
            String patientId,
            String phase,
            String reportType,
            long sequence,
            boolean warmup,
            long durationMicros,
            long allocatedBytes,
            long parseMicros,
            int inputResources,
            int outputResources,
            int initialPopulationCount) {
    }
}
