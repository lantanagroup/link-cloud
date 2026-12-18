package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.records.MeasureReportGenerated;
import com.lantanagroup.link.shared.kafka.KafkaKeys;
import com.lantanagroup.link.shared.kafka.Topics;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.support.SendResult;

import java.util.concurrent.CompletableFuture;
import java.util.concurrent.TimeUnit;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.Mockito.*;

@SuppressWarnings("unchecked")
class MeasureReportGeneratedProducerTest {
    @Test
    void waitsForBrokerAcknowledgementAndPropagatesAsynchronousFailure() throws Exception {
        KafkaTemplate<String, MeasureReportGenerated> template = mock(KafkaTemplate.class);
        var acknowledgement = new CompletableFuture<SendResult<String, MeasureReportGenerated>>();
        when(template.send(any(ProducerRecord.class))).thenReturn(acknowledgement);
        var producer = new MeasureReportGeneratedProducer(template);
        var patient = new PatientReportingEvaluationStatus();
        patient.setCorrelationId("correlation-1");
        patient.setFacilityId("facility-1");
        patient.setPatientId("patient-1");
        var report = new PatientReportingEvaluationStatus.Report();
        report.setReportTrackingId("report-1");
        report.setReportable(true);
        var publishing = CompletableFuture.runAsync(() ->
                producer.produceMeasureReportGeneratedRecord(patient, report, "measure-report", null, null));
        try {
            verify(template, timeout(2000)).send(any(ProducerRecord.class));
            assertFalse(publishing.isDone());
            acknowledgement.completeExceptionally(new IllegalStateException("broker unavailable"));
            var error = assertThrows(java.util.concurrent.ExecutionException.class,
                    () -> publishing.get(5, TimeUnit.SECONDS));
            assertEquals("Failed to produce MeasureReportGenerated message", error.getCause().getMessage());
        } finally {
            acknowledgement.complete(null);
        }
    }

    @Test
    @SuppressWarnings("unchecked")
    void produce_keysByPatientAndKeepsIdsOnTheValue() {
        KafkaTemplate<String, MeasureReportGenerated> template = mock(KafkaTemplate.class);
        when(template.send(any(ProducerRecord.class))).thenReturn(CompletableFuture.completedFuture(null));
        MeasureReportGeneratedProducer producer = new MeasureReportGeneratedProducer(template);

        PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
        status.setFacilityId("facility-1");
        status.setPatientId("patient-9");
        status.setCorrelationId("corr-1");
        PatientReportingEvaluationStatus.Report report = new PatientReportingEvaluationStatus.Report();
        report.setReportTrackingId("track-1");
        report.setReportType("TypeA");
        report.setReportable(true);

        ArgumentCaptor<ProducerRecord<String, MeasureReportGenerated>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);

        producer.produceMeasureReportGeneratedRecord(status, report, "mr-1", "uri", "blob");

        verify(template).send(captor.capture());
        ProducerRecord<String, MeasureReportGenerated> sent = captor.getValue();
        assertEquals(Topics.MEASURE_REPORT_GENERATED, sent.topic());
        assertNull(sent.partition());
        assertEquals(KafkaKeys.forPatient("facility-1", "patient-9"), sent.key());
        assertEquals("facility-1", sent.value().getFacilityId());
        assertEquals("patient-9", sent.value().getPatientId());
        assertEquals("mr-1", sent.value().getMeasureReportId());
    }

    @Test
    @SuppressWarnings("unchecked")
    void produce_rejectsAMissingPatientId() {
        KafkaTemplate<String, MeasureReportGenerated> template = mock(KafkaTemplate.class);
        when(template.send(any(ProducerRecord.class))).thenReturn(CompletableFuture.completedFuture(null));
        MeasureReportGeneratedProducer producer = new MeasureReportGeneratedProducer(template);

        PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
        status.setFacilityId("facility-1");
        status.setCorrelationId("corr-1");
        PatientReportingEvaluationStatus.Report report = new PatientReportingEvaluationStatus.Report();
        report.setReportTrackingId("track-1");

        assertThrows(IllegalArgumentException.class,
                () -> producer.produceMeasureReportGeneratedRecord(status, report, "mr-1", null, null));
        verify(template, never()).send(any(ProducerRecord.class));
    }
}
