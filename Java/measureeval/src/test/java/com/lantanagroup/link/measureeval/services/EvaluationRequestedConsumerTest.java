package com.lantanagroup.link.measureeval.services;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.records.DataAcquisitionRequested;
import com.lantanagroup.link.measureeval.records.EvaluationRequested;
import com.lantanagroup.link.measureeval.repositories.PatientReportingEvaluationStatusRepository;
import com.lantanagroup.link.measureeval.repositories.ResourceRepository;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.MeasureReport;
import org.hl7.fhir.r4.model.Patient;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.mockito.ArgumentCaptor;
import org.mockito.Mock;
import org.mockito.MockitoAnnotations;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;

import java.util.Collections;
import java.util.Date;
import java.util.List;
import java.util.Optional;
import java.util.function.Predicate;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.Mockito.*;

class EvaluationRequestedConsumerTest {

    @Mock
    private ResourceRepository resourceRepository;

    @Mock
    private PatientReportingEvaluationStatusRepository patientStatusRepository;

    @Mock
    private Predicate<MeasureReport> reportabilityPredicate;

    @Mock
    private KafkaTemplate<String, DataAcquisitionRequested> dataAcquisitionRequestedTemplate;

    @Mock
    private MeasureEvalMetrics measureEvalMetrics;

    @Mock
    private PatientStatusBundler patientStatusBundler;

    @Mock
    private MeasureReportGeneratedProducer measureReportGeneratedProducer;

    @Mock
    private BlobStorageService blobStorageService;

    @Mock
    private EvaluateMeasureService evaluateMeasureService;

    @Mock
    private ConsumerRecordRecoverer recoverer;

    @Mock
    private FhirContext fhirContext;

    @Mock private ReportStatusUpdatedProducer reportStatusUpdatedProducer;

    private AutoCloseable mocks;
    private EvaluationRequestedConsumer consumer;

    @BeforeEach
    void setUp() {
        mocks = MockitoAnnotations.openMocks(this);
        consumer = new EvaluationRequestedConsumer(
                resourceRepository,
                patientStatusRepository,
                reportabilityPredicate,
                dataAcquisitionRequestedTemplate,
                measureEvalMetrics,
                patientStatusBundler,
                measureReportGeneratedProducer,
                blobStorageService,
                evaluateMeasureService,
                recoverer,
                fhirContext, reportStatusUpdatedProducer);
    }

    @AfterEach
    void tearDown() throws Exception {
        consumer.close();
        mocks.close();
    }

    private ConsumerRecord<String, EvaluationRequested> buildRecord(String facilityId, EvaluationRequested value) {
        return new ConsumerRecord<>("topic", 0, 0, facilityId, value);
    }

    private PatientReportingEvaluationStatus buildPatientStatus(String facilityId, String patientId, String reportTrackingId) {
        PatientReportingEvaluationStatus.Report report = new PatientReportingEvaluationStatus.Report();
        report.setReportTrackingId(reportTrackingId);

        PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
        status.setFacilityId(facilityId);
        status.setPatientId(patientId);
        status.setCorrelationId("correlation-1");
        status.setReports(Collections.singletonList(report));
        return status;
    }

    @Test
    void process_patientStatusNotFound_throwsIllegalStateException() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");

        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.empty());

        assertThrows(IllegalStateException.class,
                () -> consumer.process(buildRecord("facility-1", value)));

        verifyNoInteractions(evaluateMeasureService);
    }

    @Test
    void process_previousReportsClinicalDataRemoved_isRefused_andNothingIsWritten() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");
        PatientReportingEvaluationStatus patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");
        patientStatus.getReports().get(0).setClinicalDataRemovedDate(new Date());
        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(patientStatus));

        // ValidationException is in the recoverer's non-retryable set, so this goes straight to -Error.
        assertThrows(ValidationException.class, () -> consumer.process(buildRecord("facility-1", value)));

        verifyNoInteractions(patientStatusBundler, evaluateMeasureService, measureReportGeneratedProducer);
        verify(patientStatusRepository, never()).insert(any(PatientReportingEvaluationStatus.class));
    }

    @Test
    void process_clinicalDataRemovedWhileTheResourcesWereRead_isRefused_andNothingIsWritten() {
        PatientReportingEvaluationStatus removed = buildPatientStatus("facility-1", "patient-1", "report-1");
        removed.getReports().get(0).setClinicalDataRemovedDate(new Date());

        assertRefusedWhenStatusBecomes(Optional.of(removed));
    }

    @Test
    void process_reportPurgedWhileTheResourcesWereRead_isRefused_andNothingIsWritten() {
        assertRefusedWhenStatusBecomes(Optional.empty());
    }

    /** The status document is unmarked before the resources are read, and like this after. */
    private void assertRefusedWhenStatusBecomes(Optional<PatientReportingEvaluationStatus> after) {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");
        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(buildPatientStatus("facility-1", "patient-1", "report-1")))
                .thenReturn(after);
        when(patientStatusBundler.createBundle("facility-1", "correlation-1")).thenReturn(new Bundle());

        assertThrows(ValidationException.class, () -> consumer.process(buildRecord("facility-1", value)));

        verify(patientStatusBundler).createBundle("facility-1", "correlation-1");
        verifyNoInteractions(evaluateMeasureService, measureReportGeneratedProducer, blobStorageService);
        verify(patientStatusRepository, never()).insert(any(PatientReportingEvaluationStatus.class));
    }

    @Test
    void process_anotherReportsClinicalDataRemoved_isStillEvaluated() {
        // The correlation is shared, and its resources are kept for the report being regenerated.
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");
        PatientReportingEvaluationStatus patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");
        PatientReportingEvaluationStatus.Report removed = new PatientReportingEvaluationStatus.Report();
        removed.setReportTrackingId("report-2");
        removed.setClinicalDataRemovedDate(new Date());
        patientStatus.setReports(List.of(removed, patientStatus.getReports().get(0)));
        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(patientStatus));
        when(patientStatusBundler.createBundle("facility-1", "correlation-1")).thenReturn(new Bundle());

        assertDoesNotThrow(() -> consumer.process(buildRecord("facility-1", value)));
        verify(patientStatusBundler).createBundle("facility-1", "correlation-1");
    }

    @Test
    void process_valueFacilityWinsOverLegacyKey() {
        EvaluationRequested value = new EvaluationRequested();
        value.setFacilityId("from-value");
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");

        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "from-value", "patient-1", "report-1"))
                .thenReturn(Optional.empty());

        assertThrows(IllegalStateException.class,
                () -> consumer.process(new ConsumerRecord<>("topic", 0, 0, "{\"facilityId\":\"from-key\"}", value)));

        verify(patientStatusRepository).findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "from-value", "patient-1", "report-1");
    }

    @Test
    void process_colonKeyIsNotParsedWhenValueOmitsFacility() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");

        assertThrows(ValidationException.class,
                () -> consumer.process(new ConsumerRecord<>("topic", 0, 0, "facility-1:patient-1", value)));

        verifyNoInteractions(patientStatusRepository);
    }

    @Test
    void process_patientStatusFound_emptyBundle_doesNotCallEvaluateMeasure() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");

        PatientReportingEvaluationStatus patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");

        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(patientStatus));
        when(patientStatusBundler.createBundle("facility-1", "correlation-1"))
                .thenReturn(new Bundle());

        assertDoesNotThrow(() -> consumer.process(buildRecord("facility-1", value)));

        verifyNoInteractions(evaluateMeasureService);
        verify(measureReportGeneratedProducer).produceMeasureReportGeneratedRecord(any(), any(), any(), isNull(), isNull(), any());
        verifyNoInteractions(blobStorageService);
    }

    @Test
    void process_patientStatusFound_nonEmptyBundle_callsEvaluateMeasure() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");

        PatientReportingEvaluationStatus patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");

        Bundle bundle = new Bundle();
        bundle.addEntry().setResource(new Patient().setId("patient-1"));

        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(patientStatus));
        when(patientStatusBundler.createBundle("facility-1", "correlation-1"))
                .thenReturn(bundle);

        MeasureReport measureReport = new MeasureReport();
        measureReport.setId("measure-report-1");
        when(evaluateMeasureService.evaluateMeasure(any(), any(), any())).thenReturn(measureReport);
        when(reportabilityPredicate.test(measureReport)).thenReturn(false);

        assertDoesNotThrow(() -> consumer.process(buildRecord("facility-1", value)));

        ArgumentCaptor<PatientReportingEvaluationStatus.Report> reportCaptor =
                ArgumentCaptor.forClass(PatientReportingEvaluationStatus.Report.class);
        verify(evaluateMeasureService).evaluateMeasure(any(), reportCaptor.capture(), eq(bundle));
        assertEquals("tracking-1", reportCaptor.getValue().getReportTrackingId());
    }

    @Test
    @SuppressWarnings("unchecked")
    void consume_statusPublicationFailureAcknowledgesRegenerationWithoutRetryingEvaluation() {
        var value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");
        var patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");
        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1")).thenReturn(Optional.of(patientStatus));
        var bundle = new Bundle();
        bundle.addEntry().setResource(new Patient().setId("patient-1"));
        when(patientStatusBundler.createBundle("facility-1", "correlation-1")).thenReturn(bundle);
        when(evaluateMeasureService.evaluateMeasure(any(), any(), any())).thenReturn(new MeasureReport());
        when(reportabilityPredicate.test(any())).thenReturn(true);
        KafkaTemplate<com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdatedKey,
                com.lantanagroup.link.shared.kafka.records.reportstatus.ReportStatusUpdated> statusTemplate =
                mock(KafkaTemplate.class);
        when(statusTemplate.send(any(org.apache.kafka.clients.producer.ProducerRecord.class)))
                .thenReturn(java.util.concurrent.CompletableFuture.failedFuture(new RuntimeException("status unavailable")));
        org.springframework.test.util.ReflectionTestUtils.setField(consumer, "reportStatusUpdatedProducer",
                new ReportStatusUpdatedProducer(statusTemplate, patientStatusRepository));
        var record = buildRecord("facility-1", value);
        record.headers().add(com.lantanagroup.link.shared.kafka.Headers.CORRELATION_ID,
                com.lantanagroup.link.shared.kafka.Headers.getBytes("new-correlation"));
        var acknowledgment = mock(org.springframework.kafka.support.Acknowledgment.class);

        consumer.consume(record, acknowledgment);

        verify(acknowledgment, timeout(2000)).acknowledge();
        verify(evaluateMeasureService).evaluateMeasure(any(), any(), any());
        verify(blobStorageService).storePatientInBlobStorage(any(), any(), any(), any());
        verify(statusTemplate, times(2)).send(any(org.apache.kafka.clients.producer.ProducerRecord.class));
        verifyNoInteractions(recoverer);
    }

    @Test
    void process_patientStatusFound_nonEmptyBundle_reportable_callsBlobStorage() {
        EvaluationRequested value = new EvaluationRequested();
        value.setPatientId("patient-1");
        value.setPreviousReportId("report-1");
        value.setReportTrackingId("tracking-1");

        PatientReportingEvaluationStatus patientStatus = buildPatientStatus("facility-1", "patient-1", "report-1");

        Bundle bundle = new Bundle();
        bundle.addEntry().setResource(new Patient().setId("patient-1"));

        when(patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                "facility-1", "patient-1", "report-1"))
                .thenReturn(Optional.of(patientStatus));
        when(patientStatusBundler.createBundle("facility-1", "correlation-1"))
                .thenReturn(bundle);

        MeasureReport measureReport = new MeasureReport();
        measureReport.setId("measure-report-1");
        when(evaluateMeasureService.evaluateMeasure(any(), any(), any())).thenReturn(measureReport);
        when(reportabilityPredicate.test(measureReport)).thenReturn(true);

        assertDoesNotThrow(() -> consumer.process(buildRecord("facility-1", value)));

        verify(blobStorageService).storePatientInBlobStorage(any(), any(), eq(measureReport), any());
        verifyNoInteractions(measureReportGeneratedProducer);
        var order = inOrder(blobStorageService, reportStatusUpdatedProducer);
        order.verify(blobStorageService).storePatientInBlobStorage(any(), any(), eq(measureReport), any());
        order.verify(reportStatusUpdatedProducer).publishSuccess(any(),
                eq(com.lantanagroup.link.measureeval.entities.QueryType.INITIAL), anyLong(), any());
        order.verify(reportStatusUpdatedProducer).publishSuccess(any(),
                eq(com.lantanagroup.link.measureeval.entities.QueryType.SUPPLEMENTAL), anyLong(), any());
    }
}
