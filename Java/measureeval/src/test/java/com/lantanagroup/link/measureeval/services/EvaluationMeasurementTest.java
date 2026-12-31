package com.lantanagroup.link.measureeval.services;

import ca.uhn.fhir.context.FhirContext;
import ch.qos.logback.classic.Logger;
import ch.qos.logback.classic.spi.ILoggingEvent;
import ch.qos.logback.core.read.ListAppender;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.measureeval.configs.EvaluationMeasurementSettings;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.Resource;
import com.lantanagroup.link.measureeval.repositories.ResourceRepository;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.CodeableConcept;
import org.hl7.fhir.r4.model.Coding;
import org.hl7.fhir.r4.model.MeasureReport;
import org.hl7.fhir.r4.model.Patient;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.slf4j.LoggerFactory;

import java.util.List;
import java.util.function.Supplier;

import static org.assertj.core.api.Assertions.assertThat;
import static org.assertj.core.api.Assertions.assertThatThrownBy;
import static org.mockito.Mockito.mock;

class EvaluationMeasurementTest {
    private final Logger logger = (Logger) LoggerFactory.getLogger(EvaluationMeasurement.class);
    private final ListAppender<ILoggingEvent> log = new ListAppender<>();
    private byte[] kept;

    @BeforeEach
    void captureLog() {
        log.start();
        logger.addAppender(log);
    }

    @AfterEach
    void releaseLog() {
        logger.detachAppender(log);
    }

    @Test
    void switchedOff_returnsTheReportAndLogsNothing() {
        MeasureReport expected = createReport();

        assertThat(run(create(false, 0), "INITIAL", () -> expected)).isSameAs(expected);
        assertThat(log.list).isEmpty();
    }

    @Test
    void switchedOn_logsWhatTheEvaluationCost() throws Exception {
        run(create(true, 0), "INITIAL", () -> {
            kept = new byte[1_000_000];
            try {
                Thread.sleep(20);
            } catch (InterruptedException e) {
                throw new IllegalStateException(e);
            }
            return createReport();
        });

        JsonNode record = readRecord(0);
        assertThat(kept).isNotNull();
        assertThat(record.get("durationMicros").asLong()).isBetween(15_000L, 5_000_000L);
        assertThat(record.get("allocatedBytes").asLong()).isBetween(1_000_000L, 1_200_000L);
        assertThat(record.get("parseMicros").asLong()).isPositive();
        assertThat(record.get("inputResources").asInt()).isEqualTo(1);
        assertThat(record.get("outputResources").asInt()).isEqualTo(1);
        assertThat(record.get("initialPopulationCount").asInt()).isEqualTo(1);
    }

    /** The fields of DotNet/ServiceTests/Resources/Contracts/evaluation-measurement.json, in the same order. */
    @Test
    void writesTheFieldsThatMeasureEvalFirelyWrites() throws Exception {
        run(create(true, 0), "SUPPLEMENTAL", this::createReport);

        JsonNode record = readRecord(0);
        assertThat(record.fieldNames()).toIterable().containsExactly(
                "runId", "service", "facilityId", "patientId", "phase", "reportType", "sequence", "warmup",
                "durationMicros", "allocatedBytes", "parseMicros", "inputResources", "outputResources",
                "initialPopulationCount");
        assertThat(record.get("runId").asText()).isEqualTo("run-1");
        assertThat(record.get("service").asText()).isEqualTo("MeasureEval");
        assertThat(record.get("facilityId").asText()).isEqualTo("facility-1");
        assertThat(record.get("patientId").asText()).isEqualTo("patient-1");
        assertThat(record.get("phase").asText()).isEqualTo("Supplemental");
        assertThat(record.get("reportType").asText()).isEqualTo("measure-1");
    }

    @Test
    void marksTheFirstEvaluationsAsWarmup() throws Exception {
        EvaluationMeasurement measurement = create(true, 1);
        run(measurement, "INITIAL", this::createReport);
        run(measurement, "INITIAL", this::createReport);

        assertThat(readRecord(0).get("warmup").asBoolean()).isTrue();
        assertThat(readRecord(1).get("warmup").asBoolean()).isFalse();
        assertThat(readRecord(1).get("sequence").asLong()).isEqualTo(2);
    }

    @Test
    void repeatedOrFailedEvaluation_logsNothing() {
        run(create(true, 0), null, this::createReport);
        assertThatThrownBy(() -> run(create(true, 0), "INITIAL", () -> {
            throw new IllegalStateException("failed");
        })).hasMessage("failed");

        assertThat(log.list).isEmpty();
    }

    private static EvaluationMeasurement create(boolean enabled, int warmupEvaluations) {
        return new EvaluationMeasurement(new EvaluationMeasurementSettings(enabled, "run-1", warmupEvaluations));
    }

    private static MeasureReport run(EvaluationMeasurement measurement, String phase, Supplier<MeasureReport> evaluate) {
        PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
        status.setFacilityId("facility-1");
        status.setPatientId("patient-1");
        Resource patient = new Resource();
        patient.setResource("{\"resourceType\":\"Patient\",\"id\":\"patient-1\"}");
        Bundle bundle = new PatientStatusBundler(mock(ResourceRepository.class), FhirContext.forR4Cached())
                .createBundleFromResources(List.of(patient));
        return measurement.run(evaluate, phase, status, "measure-1", bundle);
    }

    private JsonNode readRecord(int index) throws Exception {
        String message = log.list.get(index).getFormattedMessage();
        assertThat(message).startsWith("EVALUATION_MEASUREMENT {");
        return new ObjectMapper().readTree(message.substring("EVALUATION_MEASUREMENT ".length()));
    }

    private MeasureReport createReport() {
        MeasureReport report = new MeasureReport();
        report.addContained(new Patient());
        report.addGroup().addPopulation().setCount(1).setCode(new CodeableConcept().addCoding(
                new Coding("http://terminology.hl7.org/CodeSystem/measure-population", "initial-population", null)));
        return report;
    }
}
