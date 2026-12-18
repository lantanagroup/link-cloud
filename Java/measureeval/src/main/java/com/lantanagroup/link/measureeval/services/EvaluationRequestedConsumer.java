package com.lantanagroup.link.measureeval.services;

import ca.uhn.fhir.context.FhirContext;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.ReportableEvent;
import com.lantanagroup.link.measureeval.entities.QueryType;
import com.lantanagroup.link.measureeval.records.DataAcquisitionRequested;
import com.lantanagroup.link.measureeval.records.EvaluationRequested;
import com.lantanagroup.link.measureeval.repositories.PatientReportingEvaluationStatusRepository;
import com.lantanagroup.link.measureeval.repositories.ResourceRepository;
import com.lantanagroup.link.shared.exceptions.ValidationException;
import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.KafkaIdentity;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.utils.DiagnosticNames;
import io.opentelemetry.api.common.Attributes;
import io.opentelemetry.api.trace.Span;
import org.apache.commons.lang3.StringUtils;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.MeasureReport;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.slf4j.MDC;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.kafka.annotation.KafkaListener;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.stereotype.Service;

import java.util.Objects;
import java.util.Optional;
import java.util.UUID;
import java.util.concurrent.TimeUnit;
import java.util.function.Predicate;

import static io.opentelemetry.api.common.AttributeKey.stringKey;

@Service
public class EvaluationRequestedConsumer extends AbstractAsyncConsumer<String, EvaluationRequested> {

    private static final Logger logger = LoggerFactory.getLogger(EvaluationRequestedConsumer.class);
    private final PatientReportingEvaluationStatusRepository patientStatusRepository;
    private final Predicate<MeasureReport> reportabilityPredicate;
    private final MeasureEvalMetrics measureEvalMetrics;
    private final PatientStatusBundler patientStatusBundler;
    private final MeasureReportGeneratedProducer measureReportGeneratedProducer;
    private final BlobStorageService blobStorageService;
    private final EvaluateMeasureService evaluateMeasureService;
    private final FhirContext fhirContext;
    private final ReportStatusUpdatedProducer reportStatusUpdatedProducer;

    EvaluationRequestedConsumer(ResourceRepository resourceRepository,
                                PatientReportingEvaluationStatusRepository patientStatusRepository,
                                Predicate<MeasureReport> reportabilityPredicate,
                                KafkaTemplate<String, DataAcquisitionRequested> dataAcquisitionRequestedTemplate,
                                MeasureEvalMetrics measureEvalMetrics,
                                PatientStatusBundler patientStatusBundler,
                                MeasureReportGeneratedProducer measureReportGeneratedProducer,
                                BlobStorageService blobStorageService,
                                EvaluateMeasureService evaluateMeasureService,
                                @Qualifier("evaluationRequestedRecoverer") ConsumerRecordRecoverer recoverer,
                                FhirContext fhirContext, ReportStatusUpdatedProducer reportStatusUpdatedProducer) {
        super(recoverer);
        this.patientStatusRepository = patientStatusRepository;
        this.reportabilityPredicate = reportabilityPredicate;
        this.measureEvalMetrics = measureEvalMetrics;
        this.patientStatusBundler = patientStatusBundler;
        this.measureReportGeneratedProducer = measureReportGeneratedProducer;
        this.blobStorageService = blobStorageService;
        this.evaluateMeasureService = evaluateMeasureService;
        this.fhirContext = fhirContext;
        this.reportStatusUpdatedProducer = reportStatusUpdatedProducer;
    }

    @KafkaListener(topics = Topics.EVALUATION_REQUESTED, containerFactory = "manualAckListenerContainerFactory")
    public void consume(
            ConsumerRecord<String, EvaluationRequested> record,
            Acknowledgment acknowledgment) {
        doConsume(record, acknowledgment);
    }

    @Override
    protected void process(ConsumerRecord<String, EvaluationRequested> record) {
        long started = System.nanoTime();
        try {
            String correlationId = Headers.getCorrelationId(record.headers());

            Span currentSpan = Span.current();
            MDC.put("traceId", currentSpan.getSpanContext().getTraceId());
            MDC.put("spanId", currentSpan.getSpanContext().getSpanId());

            EvaluationRequested value = record.value();
            String facilityId = KafkaIdentity.facility(value == null ? null : value.getFacilityId(), record.key());
            String patientId = KafkaIdentity.patient(value == null ? null : value.getPatientId(), record.key());
            if (facilityId == null || facilityId.isBlank()) {
                throw new ValidationException("Facility ID is null or empty.");
            }
            if (value != null && patientId != null && !patientId.isBlank()) {
                value.setPatientId(patientId);
            }
            Attributes attributes = Attributes.builder().put(stringKey(DiagnosticNames.FACILITY_ID), facilityId).build();
            measureEvalMetrics.IncrementRecordsReceivedCounter(attributes);
            var patientReportStatus = findPreviousStatus(facilityId, value).orElse(null);

            if (patientReportStatus != null) {
                requireClinicalData(patientReportStatus, value.getPreviousReportId());
                var bundle = patientStatusBundler.createBundle(facilityId, patientReportStatus.getCorrelationId());
                requireClinicalDataStillThere(facilityId, value);
                evaluateMeasures(correlationId, value, patientReportStatus, bundle, record.headers());
            } else {
                logger.warn("Patient status not found for facilityId: {}, patientId: {}, reportTrackingId: {}. EvaluationRequested event not fully processed.", facilityId, patientId, value.getPreviousReportId());
                throw new IllegalStateException("Patient status not found for previous report ID");
            }
        } catch (RuntimeException ex) {
            reportStatusUpdatedProducer.noteFailedAttempt(record,
                    TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started));
            throw ex;
        }
    }

    private Optional<PatientReportingEvaluationStatus> findPreviousStatus(String facilityId, EvaluationRequested value) {
        return patientStatusRepository.findByFacilityIdAndPatientIdAndReportsReportTrackingId(
                facilityId, value.getPatientId(), value.getPreviousReportId());
    }

    /**
     * Refuses a report that data retention started on while its resources were being read, since some may have been
     * missed. Retention records the removal before it deletes anything, so if none is recorded now, all were read. A
     * purge leaves no status document to find.
     */
    private void requireClinicalDataStillThere(String facilityId, EvaluationRequested value) {
        PatientReportingEvaluationStatus current = findPreviousStatus(facilityId, value)
                .orElseThrow(EvaluationRequestedConsumer::clinicalDataRemoved);
        requireClinicalData(current, value.getPreviousReportId());
    }

    /**
     * Refuses to evaluate from a report whose clinical data was removed by data retention. Its resources are gone, or
     * kept only for another report, and evaluating nothing would overwrite the results with "not reportable". It can
     * never succeed, so it goes straight to the -Error topic.
     */
    private static void requireClinicalData(PatientReportingEvaluationStatus patientStatus, String previousReportId) {
        boolean removed = patientStatus.getReports().stream()
                .filter(report -> StringUtils.equals(report.getReportTrackingId(), previousReportId))
                .anyMatch(report -> report.getClinicalDataRemovedDate() != null);
        if (removed) {
            throw clinicalDataRemoved();
        }
    }

    private static ValidationException clinicalDataRemoved() {
        return new ValidationException("The previous report's clinical data was removed by data retention");
    }

    private void evaluateMeasures (String correlationId, EvaluationRequested value, PatientReportingEvaluationStatus patientStatus, Bundle bundle) {
        evaluateMeasures(correlationId, value, patientStatus, bundle, null);
    }

    private void evaluateMeasures (String correlationId, EvaluationRequested value, PatientReportingEvaluationStatus patientStatus, Bundle bundle, org.apache.kafka.common.header.Headers inboundHeaders) {
        long started = System.nanoTime();
        if (logger.isDebugEnabled()) {
            logger.debug("Evaluating measures");
        }

        //create new PatientReportingEvaluationStatus and save it
        var newPatientStatus = new PatientReportingEvaluationStatus();
        newPatientStatus.setFacilityId(patientStatus.getFacilityId());
        newPatientStatus.setPatientId(patientStatus.getPatientId());
        newPatientStatus.setCorrelationId(correlationId);
        newPatientStatus.setReportableEvent(ReportableEvent.ADHOC.name());
        newPatientStatus.setReports(patientStatus.getReports().stream()
                .filter(r -> StringUtils.equals(r.getReportTrackingId(), value.getPreviousReportId()))
                .map(r -> {
                    var report = new PatientReportingEvaluationStatus.Report();
                    report.setReportType(r.getReportType());
                    report.setFrequency(r.getFrequency());
                    report.setStartDate(r.getStartDate());
                    report.setEndDate(r.getEndDate());
                    report.setReportTrackingId(value.getReportTrackingId());
                    return report;
                })
                .toList());
        patientStatusRepository.insert(newPatientStatus);

        for (PatientReportingEvaluationStatus.Report r : newPatientStatus.getReports()) {
            MeasureReport measureReport;
            if (bundle.hasEntry()) {
                measureReport = evaluateMeasureService.evaluateMeasure(newPatientStatus, r, bundle);
                if (measureReport.getIdPart() == null) {
                    measureReport.setId(UUID.randomUUID().toString());
                }
            } else {
                measureReport = null;
            }

            boolean reportable = measureReport != null && reportabilityPredicate.test(measureReport);
            r.setReportable(reportable);
            if (reportable) {
                blobStorageService.storePatientInBlobStorage(newPatientStatus, r, measureReport, inboundHeaders);
            } else {
                String measureReportId = measureReport == null ? UUID.randomUUID().toString() : measureReport.getIdPart();
                measureReportGeneratedProducer.produceMeasureReportGeneratedRecord(newPatientStatus, r, measureReportId, null, null, inboundHeaders);
            }
        }

        patientStatusRepository.save(newPatientStatus);
        boolean reportablePatient = newPatientStatus.getReports().stream().anyMatch(PatientReportingEvaluationStatus.Report::getReportable);

        // if at least one reportable measure, increment the reportable patient counter otherwise increment the non-reportable patient counter
        updatePatientMetrics(value, newPatientStatus, reportablePatient);
        long elapsed = TimeUnit.NANOSECONDS.toMillis(System.nanoTime() - started);
        // Regeneration runs reportability and final evaluation together, with no acquisition loop.
        reportStatusUpdatedProducer.publishSuccess(newPatientStatus,
                QueryType.INITIAL, elapsed, inboundHeaders);
        reportStatusUpdatedProducer.publishSuccess(newPatientStatus,
                QueryType.SUPPLEMENTAL, elapsed, inboundHeaders);
    }

    private void updatePatientMetrics (EvaluationRequested value, PatientReportingEvaluationStatus patientStatus, boolean reportablePatient) {
        Attributes attributes = MeasureEvalMetrics.buildPatientOutcomeAttributes(null, patientStatus);
            measureEvalMetrics.IncrementPatientReportableCounter(attributes, reportablePatient);

    }
}
