package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import com.azure.core.util.BinaryData;
import com.azure.storage.blob.BlobUrlParts;
import com.fasterxml.jackson.core.JsonProcessingException;
import com.fasterxml.jackson.databind.JsonNode;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.Timer;
import com.lantanagroup.link.shared.entities.PatientSubmissionModel;
import com.lantanagroup.link.shared.kafka.AbstractAsyncConsumer;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.kafka.Topics;
import com.lantanagroup.link.shared.services.ReportClient;
import com.lantanagroup.link.shared.utils.DiagnosticNames;
import com.lantanagroup.link.shared.utils.LogUtils;
import com.lantanagroup.link.validation.configs.PreQualificationConfig;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.RubricCheckInfo;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.records.ReadyForValidation;
import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import com.lantanagroup.link.validation.records.ShadowFindingDto;
import com.lantanagroup.link.validation.records.ValidationComplete;
import com.lantanagroup.link.validation.records.BridgeOutcome;
import io.opentelemetry.api.common.Attributes;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.apache.kafka.common.header.internals.RecordHeaders;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Qualifier;
import org.springframework.beans.factory.annotation.Value;
import org.springframework.kafka.annotation.KafkaListener;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.Acknowledgment;
import org.springframework.stereotype.Service;

import java.util.HashMap;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.Set;
import java.util.UUID;

@Service
public class ReadyForValidationConsumer extends AbstractAsyncConsumer<ReadyForValidation.Key, ReadyForValidation> {
    private final Logger _logger = LoggerFactory.getLogger(ReadyForValidationConsumer.class);
    private final FhirContext fhirContext;
    private final ReportClient reportClient;
    private final ValidationService validationService;
    private final CategorizationService categorizationService;
    private final ResultService resultService;
    private final CategoryCountService categoryCountService;
    private final KafkaTemplate<String, ValidationComplete> validationCompleteTemplate;
    private final ValidationMetrics validationMetrics;
    private final BlobStorageService blobStorageService;
    private final PreQualificationConfig preQualificationConfig;
    private final PreQualOperationOutcomeBuilder preQualOperationOutcomeBuilder;
    private final RubricExecutionService rubricExecutionService;
    private final LegacyResultMapper legacyResultMapper;
    private final ObjectMapper objectMapper;
    private final KafkaTemplate<String, ShadowCompareEvent> shadowCompareEventTemplate;
    private final ShadowFindingsStore shadowFindingsStore;
    private final ReportStatusUpdatedProducer reportStatusUpdatedProducer;
    private final ValidationStageFailurePublisher validationStageFailurePublisher;
    private final boolean bridgeEnabled;
    private final boolean shadowEnabled;
    private final String rubricId;

    public ReadyForValidationConsumer(
            FhirContext fhirContext,
            ReportClient reportClient,
            ValidationService validationService,
            CategorizationService categorizationService,
            ResultService resultService,
            CategoryCountService categoryCountService,
            @Qualifier("defaultKafkaTemplate") KafkaTemplate<String, ValidationComplete> validationCompleteTemplate,
            ValidationMetrics validationMetrics,
            Optional<BlobStorageService> blobStorageService,
            PreQualificationConfig preQualificationConfig,
            PreQualOperationOutcomeBuilder preQualOperationOutcomeBuilder,
            RubricExecutionService rubricExecutionService,
            LegacyResultMapper legacyResultMapper,
            ObjectMapper objectMapper,
            @Qualifier("defaultKafkaTemplate") KafkaTemplate<String, ShadowCompareEvent> shadowCompareEventTemplate,
            ShadowFindingsStore shadowFindingsStore,
            @Value("${vaas.bridge.enabled:false}") boolean bridgeEnabled,
            // ADR-0003 M1: the MeasureReport submission path always evaluates this rubric; see "Rubric selection".
            @Value("${vaas.bridge.rubric-id:measure-report-submission-v1}") String rubricId,
            // ADR-0003 shadow-run: independent of bridgeEnabled -- works in either direction.
            @Value("${vaas.bridge.shadow-enabled:false}") boolean shadowEnabled,
            ReportStatusUpdatedProducer reportStatusUpdatedProducer,
            ValidationStageFailurePublisher validationStageFailurePublisher,
            @Qualifier("readyForValidationRecoverer") ConsumerRecordRecoverer recoverer) {
        super(recoverer);
        this.fhirContext = fhirContext;
        this.reportClient = reportClient;
        this.validationService = validationService;
        this.categorizationService = categorizationService;
        this.resultService = resultService;
        this.categoryCountService = categoryCountService;
        this.validationCompleteTemplate = validationCompleteTemplate;
        this.validationMetrics = validationMetrics;
        this.blobStorageService = blobStorageService.orElse(null);
        this.preQualificationConfig = preQualificationConfig;
        this.preQualOperationOutcomeBuilder = preQualOperationOutcomeBuilder;
        this.rubricExecutionService = rubricExecutionService;
        this.legacyResultMapper = legacyResultMapper;
        this.objectMapper = objectMapper;
        this.shadowCompareEventTemplate = shadowCompareEventTemplate;
        this.shadowFindingsStore = shadowFindingsStore;
        this.reportStatusUpdatedProducer = reportStatusUpdatedProducer;
        this.validationStageFailurePublisher = validationStageFailurePublisher;
        this.bridgeEnabled = bridgeEnabled;
        this.shadowEnabled = shadowEnabled;
        this.rubricId = rubricId;
    }

    @KafkaListener(topics = Topics.READY_FOR_VALIDATION, containerFactory = "manualAckListenerContainerFactory")
    public void consume(
            ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record,
            Acknowledgment acknowledgment) {
        doConsume(record, acknowledgment);
    }

    @Override
    protected void process(ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record) {
        String correlationId = Headers.getCorrelationId(record.headers());
        if ((correlationId == null || correlationId.isBlank()) && record.key() != null) {
            // Report also puts the workflow id on the ReadyForValidation key. The status contract
            // requires correlationId, so use the key when the header did not survive.
            correlationId = record.key().getCorrelationId();
        }
        _logger.info("Processing {} message for facility {}, patient {}, report {}",
                LogUtils.sanitize(record.topic()),
                LogUtils.sanitize(record.key().getFacilityId()),
                LogUtils.sanitize(record.value().getPatientId()),
                LogUtils.sanitize(record.value().getReportTrackingId()));
        String facilityId = record.key().getFacilityId();
        String patientId = record.value().getPatientId();
        String reportId = record.value().getReportTrackingId();
        String payloadUri = record.value().getPayloadUri();
        validationStageFailurePublisher.clearFailedAttempt();
        long startedAt = System.currentTimeMillis();
        Bundle bundle;
        // Only set when the rubric engine runs, using the ID already created for its rubric_result.
        // It is passed to the shadow run so the legacy comparison can share the same ID.
        List<Result> results;
        RubricResultStatus rubricStatus = null;
        UUID requestId = null;
        ValidationResultEnvelope rubricEnvelope = null;
        Map<String, RubricCheckInfo> rubricChecks = null;
        boolean isValid;
        long messageCount;
        long processingTime;
        try {
            try (Timer fetchTimer = Timer.start()) {
                bundle = getBundleFromBlobStorage(payloadUri);
                if (bundle == null) {
                    bundle = getBundleViaRest(facilityId, patientId, reportId);
                }
                _logger.info("Retrieved patient bundle with {} entries facility={} report={}",
                        bundle != null ? bundle.getEntry().size() : 0,
                        LogUtils.sanitize(facilityId),
                        LogUtils.sanitize(reportId));
                if (Headers.isPerformanceMode(record.headers())) {
                    Attributes fetchAttributes = Attributes.builder()
                            .put(DiagnosticNames.FACILITY_ID, facilityId)
                            .build();
                    validationMetrics.recordReportFetchDuration(fetchTimer.getMilliseconds(), fetchAttributes);
                }
            }
            if (bridgeEnabled) {
                RubricEngineResult engineResult = evaluateViaRubricEngine(
                        correlationId, facilityId, patientId, reportId, bundle);
                results = engineResult.results();
                rubricStatus = engineResult.status();
                requestId = engineResult.requestId();
                rubricEnvelope = engineResult.envelope();
                rubricChecks = engineResult.checks();
            } else {
                results = validate(facilityId, patientId, reportId, bundle);
            }
            appendPreQualOperationOutcome(bundle, results, rubricEnvelope, rubricChecks, payloadUri, patientId);
            // passed is the same gate ValidationComplete already publishes. messageCount counts every
            // result from this stage, including uncategorized results and every category and severity.
            isValid = checkIsValid(results, rubricStatus);
            messageCount = results.size();
            processingTime = System.currentTimeMillis() - startedAt;
            // Status goes out before ValidationComplete. A failed status send must not leave a
            // ValidationComplete behind: the inbound record retries, and a repeated status event is
            // acceptable. A repeated ValidationComplete is not.
            reportStatusUpdatedProducer.publishSuccess(
                    reportId,
                    patientId,
                    correlationId,
                    processingTime,
                    isValid,
                    messageCount,
                    record.headers());
            produceValidationCompleteRecord(correlationId, facilityId, patientId, reportId, isValid, record.headers());
        } catch (Exception ex) {
            // The recoverer publishes isSuccess=false only when this record is dead-lettered.
            validationStageFailurePublisher.noteFailedAttempt(System.currentTimeMillis() - startedAt);
            throw ex;
        }

        if (shadowEnabled) {
            try {
                publishShadowCompareEvent(requestId, correlationId, facilityId, patientId, reportId, payloadUri,
                        bridgeEnabled, isValid, results);
            } catch (Exception e) {
                _logger.warn("Failed to publish ShadowCompareEvent for report {}; skipping shadow comparison",
                        LogUtils.sanitize(reportId), e);
            }
        }
    }

    /** Pairs the rubric engine's output with the rubric status (for the isValid gate), the request id
     * already minted for its rubric_result row, so it can be forwarded on {@link ShadowCompareEvent}, and the
     * envelope itself and its rubric's checks, which the pre-qualification OperationOutcome is built from. */
    private record RubricEngineResult(List<Result> results,
                                      RubricResultStatus status,
                                      UUID requestId,
                                      ValidationResultEnvelope envelope,
                                      Map<String, RubricCheckInfo> checks) {
    }

    /**
     * Sends the already-computed result to {@code ShadowValidationConsumer}, which runs the other
     * engine and compares the results. This is asynchronous so shadow failures never affect validation.
     * <p>
     * The findings go to blob storage and the event carries the blob name (a claim check), because one patient's
     * findings can exceed the Kafka message size limit. Without blob storage they go on the event as before. If
     * {@code send()} throws, the blob is deleted, since the record never reached the producer. If the send fails
     * later, the blob is kept, because the event may have been appended even though the send reported failure.
     */
    private void publishShadowCompareEvent(
            UUID requestId, String correlationId, String facilityId, String patientId, String reportId,
            String payloadUri, boolean ranNewEngine, boolean isValid, List<Result> results) {
        ShadowCompareEvent event = new ShadowCompareEvent();
        event.setRequestId(requestId);
        event.setCorrelationId(correlationId);
        event.setFacilityId(facilityId);
        event.setPatientId(patientId);
        event.setReportId(reportId);
        event.setPayloadUri(payloadUri);
        event.setRanNewEngine(ranNewEngine);
        event.setAuthoritativeValid(isValid);
        List<ShadowFindingDto> findings = results.stream().map(ShadowFindingDto::from).toList();
        String findingsBlobName = shadowFindingsStore.store(facilityId, reportId, patientId, findings);
        if (findingsBlobName != null) {
            event.setAuthoritativeResultBlobName(findingsBlobName);
        } else {
            event.setAuthoritativeResult(findings);
        }

        org.apache.kafka.common.header.Headers headers = new RecordHeaders();
        if (correlationId != null) {
            headers.add(Headers.CORRELATION_ID, Headers.getBytes(correlationId));
        }
        try {
            shadowCompareEventTemplate
                    .send(new ProducerRecord<>(ShadowCompareEvent.TOPIC, null, facilityId, event, headers))
                    .whenComplete((result, ex) -> {
                        if (ex != null) {
                            // The blob is kept. A send that fails here, at delivery.timeout.ms say, may
                            // still have been appended with only the acknowledgement lost, and that event
                            // would point at the blob. The lifecycle rule on the prefix removes it if not.
                            _logger.warn("Failed to send ShadowCompareEvent for report {}",
                                    LogUtils.sanitize(reportId), ex);
                        }
                    });
        } catch (RuntimeException e) {
            // Thrown by send() itself, before the record reached the producer, so no event can point at the blob.
            shadowFindingsStore.delete(findingsBlobName);
            throw e;
        }
    }

    /**
     * Appends the pre-qualification OperationOutcome to the patient's own NDJSON blob, when enabled. Built from
     * {@code rubricEnvelope}'s findings grouped by {@code rubricChecks} when the rubric engine ran, otherwise from
     * the legacy {@code results} grouped by category.
     */
    private void appendPreQualOperationOutcome(
            Bundle bundle, List<Result> results, ValidationResultEnvelope rubricEnvelope,
            Map<String, RubricCheckInfo> rubricChecks, String payloadUri, String patientId) {
        if (!preQualificationConfig.isWritePreQualOperationOutcome()) {
            return;
        }
        if (blobStorageService == null || payloadUri == null) {
            _logger.debug("Pre-qual OperationOutcome enabled but no blob storage or payload URI; skipping append");
            return;
        }
        // Replay guard: the offset is acknowledged even when process() throws, so a later failure
        // replays this record and would append a second outcome. Keyed on oo-total, which only this
        // writer emits. Narrows the window rather than closing it; remaining gaps in LEGLINK-800.
        if (hasPreQualOperationOutcome(bundle)) {
            _logger.info("Pre-qual OperationOutcome already present in the patient NDJSON; skipping append (replay)");
            return;
        }
        PreQualOperationOutcomeBuilder.MeasureReportRef measureReport =
                preQualOperationOutcomeBuilder.resolveMeasureReport(bundle);
        boolean writeExpressions = preQualificationConfig.isWriteExpressionsInOperationOutcome();
        // The record's patient id, which is also what the blob is named after - not a bundle lookup.
        Optional<OperationOutcome> built = rubricEnvelope != null
                ? preQualOperationOutcomeBuilder.buildFromRubric(rubricEnvelope.getFindings(),
                        rubricChecks, bundle, measureReport, patientId, writeExpressions,
                        preQualificationConfig.isWriteRubricDetailsInOperationOutcome())
                : preQualOperationOutcomeBuilder.build(results, measureReport, patientId, writeExpressions);
        built.ifPresent(operationOutcome -> {
            String line = fhirContext.newJsonParser().encodeResourceToString(operationOutcome);
            String blobName = BlobUrlParts.parse(payloadUri).getBlobName();
            // blobName derives from the payloadUri carried on the Kafka record, so sanitize it
            // before logging. The append uses the original, unmodified value.
            _logger.debug("Appending pre-qual OperationOutcome ({} issues) to blob {}",
                    operationOutcome.getIssue().size(), LogUtils.sanitize(blobName));
            blobStorageService.appendResource(blobName, line);
        });
    }

    /**
     * The checks of the rubric version that produced {@code envelope}, by id. Empty when they can't be looked up:
     * the OperationOutcome and counts are still written, just without the checks' messages.
     */
    private Map<String, RubricCheckInfo> rubricChecks(ValidationResultEnvelope envelope) {
        Map<String, RubricCheckInfo> checks = new HashMap<>();
        if (envelope.getRubricId() == null) {
            return checks;
        }
        List<RubricCheck> rubricChecks;
        try {
            rubricChecks = rubricExecutionService.resolveChecks(envelope.getRubricId(), envelope.getRubricVersion());
        } catch (RuntimeException e) {
            _logger.warn("Could not load the checks of rubric {} v{}; "
                            + "the pre-qual OperationOutcome and counts will carry no failure messages",
                    LogUtils.sanitize(envelope.getRubricId()), LogUtils.sanitize(envelope.getRubricVersion()), e);
            return checks;
        }
        for (RubricCheck check : rubricChecks) {
            checks.put(check.getCheckLocalId(),
                    new RubricCheckInfo(check.getSeverityOverride(), failureMessage(check)));
        }
        return checks;
    }

    private String failureMessage(RubricCheck check) {
        if (check.getParametersJson() == null) {
            return null;
        }
        try {
            JsonNode message = objectMapper.readTree(check.getParametersJson()).path("failureMessage");
            return message.isTextual() ? message.textValue() : null;
        } catch (JsonProcessingException e) {
            _logger.debug("Unreadable parameters on rubric check {}; no failureMessage",
                    LogUtils.sanitize(check.getCheckLocalId()), e);
            return null;
        }
    }

    /**
     * True when the bundle already carries a pre-qualification OperationOutcome written by this service,
     * identified by the {@code oo-total} extension that only this writer emits.
     */
    private boolean hasPreQualOperationOutcome(Bundle bundle) {
        if (bundle == null) {
            return false;
        }
        return bundle.getEntry().stream()
                .map(Bundle.BundleEntryComponent::getResource)
                .filter(resource -> resource instanceof OperationOutcome)
                .anyMatch(resource -> ((OperationOutcome) resource)
                        .getExtensionByUrl(PreQualOperationOutcomeBuilder.OO_TOTAL_URL) != null);
    }

    private Bundle getBundleFromBlobStorage(String payloadUri) {
        if (payloadUri == null) {
            _logger.debug("No payload URI; skipping retrieval from ABS");
            return null;
        }
        if (blobStorageService == null) {
            _logger.debug("No blob storage service; skipping retrieval from ABS");
            return null;
        }
        _logger.debug("Retrieving from ABS");
        String blobName = BlobUrlParts.parse(payloadUri).getBlobName();
        BinaryData data = blobStorageService.download(blobName);
        return fhirContext.newNDJsonParser().parseResource(Bundle.class, data.toStream());
    }

    private Bundle getBundleViaRest(String facilityId, String patientId, String reportId) {
        _logger.debug("Retrieving via REST");
        PatientSubmissionModel model;

        try {
            model = reportClient.getSubmissionModel(facilityId, patientId, reportId);
        } catch (Exception ex) {
            _logger.error("Unexpected error while retrieving submission model from report service: {}",
                    LogUtils.sanitize(ex.getMessage()), ex);
            throw ex;
        }

        return model.getBundle();
    }

    private List<Result> validate(String facilityId, String patientId, String reportId, Bundle bundle) {
        List<Result> results;

        Attributes attributes;

        try (Timer timer = Timer.start()) {
            results = validationService.validate(bundle, facilityId, reportId);
            _logger.debug("Validation completed with {} results in {} seconds",
                    results.size(), String.format("%.2f", timer.getSeconds()));
            Attributes durationAttributes = Attributes.builder()
                    .put(DiagnosticNames.FACILITY_ID, facilityId)
                    .build();
            validationMetrics.recordValidationDuration(timer.getMilliseconds(), durationAttributes);
        }

        for (Result result : results) {
            result.setFacilityId(facilityId);
            result.setPatientId(patientId);
            result.setReportId(reportId);
        }

        try (Timer timer = Timer.start();
             ValidationProgressHeartbeat ignored = ValidationProgressHeartbeat.start(
                     _logger, "categorizing " + results.size() + " results", facilityId, reportId)) {
            categorizationService.categorize(results);
            attributes = buildMetricAttributes(results, facilityId);
            validationMetrics.addToValidationCounter(attributes);
            addIssueMetrics(results, attributes);
            validationMetrics.recordCategorizationDuration(timer.getMilliseconds(), attributes);
        }
        // Counts and results both replace the patient's earlier ones, so validating it again leaves one set of each.
        // Every result is passed, because unsaved ones (uncategorized or non-submit) are counted too.
        categoryCountService.recordPatientCounts(facilityId, reportId, patientId, results);
        List<Result> submittedResults = results.stream()
                .filter(result -> result.getCategories() != null
                        && result.getCategories().stream().anyMatch(Category::isSubmit))
                .toList();
        if (!submittedResults.isEmpty()) {
            _logger.info("Persisting {} submitted validation results facility={} report={}",
                    submittedResults.size(),
                    LogUtils.sanitize(facilityId),
                    LogUtils.sanitize(reportId));
        }
        // Also when the list is empty, so a patient validated again with no submitted results keeps none.
        try (ValidationProgressHeartbeat ignored = ValidationProgressHeartbeat.start(
                _logger, "persisting " + submittedResults.size() + " results", facilityId, reportId)) {
            resultService.replacePatientResults(facilityId, reportId, patientId, submittedResults);
        }
        return results;
    }

    /**
     * Evaluates the rubric engine in-process, same as the $rubric-validate REST endpoint, and maps its result
     * back into the legacy {@link Result} shape so the rest of {@code process()} doesn't care which
     * engine ran.
     */
    private RubricEngineResult evaluateViaRubricEngine(
            String correlationId, String facilityId, String patientId, String reportId, Bundle bundle) {
        Attributes attributes;
        BridgeOutcome outcome;
        ValidationResultEnvelope envelope;

        try (Timer timer = Timer.start()) {
            SubjectDto subject = SubjectDto.builder()
                    .facilityId(facilityId)
                    .patientId(patientId)
                    .reportId(reportId)
                    .build();
            // The bundle as already parsed; encoding it to JSON for the engine to parse again doubled the parsing cost.
            envelope = rubricExecutionService.evaluate(rubricId, null, subject, bundle, true, correlationId);
            outcome = legacyResultMapper.toResults(envelope, facilityId, patientId, reportId);
            _logger.debug("Rubric evaluation completed with {} results (interpretation {}) in {} seconds",
                    outcome.results().size(), outcome.status(), String.format("%.2f", timer.getSeconds()));

            attributes = buildMetricAttributes(outcome.results(), facilityId);
            validationMetrics.addToValidationCounter(attributes);
            addIssueMetrics(outcome.results(), attributes);
            validationMetrics.recordValidationDuration(timer.getMilliseconds(), attributes);
        }

        // As on the legacy path, counts and results both replace the patient's earlier ones.
        Map<String, RubricCheckInfo> checks = rubricChecks(envelope);
        categoryCountService.recordPatientCheckCounts(facilityId, reportId, patientId, envelope.getFindings(), checks);
        resultService.replacePatientResults(facilityId, reportId, patientId, outcome.results());
        return new RubricEngineResult(outcome.results(), outcome.status(), envelope.getRequestId(), envelope, checks);
    }


    private Attributes buildMetricAttributes(List<Result> results, String facilityId) {
        int[] counts = countIssuesBySeverity(results);
        String validationOutcome = (counts[0] == 0 && counts[1] == 0) ? "Passed" : "Failed";
        return Attributes.builder()
                .put(DiagnosticNames.FACILITY_ID, facilityId)
                .put(DiagnosticNames.VALIDATION_OUTCOME, validationOutcome)
                .build();
    }

    private void addIssueMetrics(List<Result> results, Attributes baseAttributes) {
        int[] counts = countIssuesBySeverity(results);
        validationMetrics.addIssues("uncategorized", counts[0], baseAttributes);
        validationMetrics.addIssues("unacceptable", counts[1], baseAttributes);
        validationMetrics.addIssues("acceptable", counts[2], baseAttributes);
    }

    /**
     * @return [uncategorized, unacceptable, acceptable]
     */
    private static int[] countIssuesBySeverity(List<Result> results) {
        int uncategorized = 0;
        int unacceptable = 0;
        int acceptable = 0;
        for (Result result : results) {
            List<Category> categories = result.getCategories();
            if (categories == null || categories.isEmpty()) {
                uncategorized++;
            } else if (categories.stream().allMatch(Category::isAcceptable)) {
                acceptable++;
            } else {
                unacceptable++;
            }
        }
        return new int[] { uncategorized, unacceptable, acceptable };
    }

    private void produceValidationCompleteRecord(
            String correlationId,
            String facilityId,
            String patientId,
            String reportId,
            boolean isValid,
            org.apache.kafka.common.header.Headers inboundHeaders) {
        ValidationComplete value = new ValidationComplete();
        value.setPatientId(patientId);
        value.setReportTrackingId(reportId);
        value.setValid(isValid);

        org.apache.kafka.common.header.Headers headers = new RecordHeaders();
        if (correlationId != null) {
            headers.add(Headers.CORRELATION_ID, Headers.getBytes(correlationId));
        }
        Headers.copyMetricsMode(inboundHeaders, headers);
        try {
            // Use .get() to make the send synchronous and wait for broker confirmation
            validationCompleteTemplate.send(
                    new ProducerRecord<>(Topics.VALIDATION_COMPLETE, null, facilityId, value, headers)).get();
        } catch (InterruptedException e) {
            Thread.currentThread().interrupt();
            throw validationCompleteNotSent(patientId, reportId, e);
        } catch (Exception e) {
            throw validationCompleteNotSent(patientId, reportId, e);
        }
    }

    // Throwing it ensures AsyncListener's catch block handles the failure (e.g., sending the source record to the
    // Error topic)
    private RuntimeException validationCompleteNotSent(String patientId, String reportId, Exception cause) {
        _logger.error("Failed to send ValidationComplete record for patient {} in report {}",
                LogUtils.sanitize(patientId), LogUtils.sanitize(reportId), cause);
        return new RuntimeException("Failed to produce ValidationComplete message", cause);
    }

    /**
     * Determines the ValidationComplete validity gate. On the bridge path, the rubric status is used:
     * ACCEPTABLE, ACCEPTABLE_WITH_INFORMATION, ACCEPTABLE_WITH_WARNINGS, and INCONCLUSIVE pass; UNACCEPTABLE
     * fails. This also avoids the legacy behavior where uncategorized findings could pass. Otherwise, validity
     * uses the legacy category rollup.
     */
    boolean checkIsValid(List<Result> results, RubricResultStatus status) {
        if (bridgeEnabled && status != null) {
            return ValidationVerdict.rubricValid(status);
        }
        return ValidationVerdict.legacyValid(results);
    }
}
