package com.lantanagroup.link.validation.services;

import ca.uhn.fhir.context.FhirContext;
import ca.uhn.fhir.parser.IParser;
import com.azure.core.util.BinaryData;
import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.entities.PatientSubmissionModel;
import com.lantanagroup.link.shared.kafka.Headers;
import com.lantanagroup.link.shared.services.ReportClient;
import com.lantanagroup.link.validation.configs.PreQualificationConfig;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.models.SubjectDto;
import com.lantanagroup.link.validation.models.FindingDto;
import com.lantanagroup.link.validation.models.RubricCheckInfo;
import com.lantanagroup.link.validation.models.ValidationResultEnvelope;
import com.lantanagroup.link.validation.records.BridgeOutcome;
import com.lantanagroup.link.validation.records.ReadyForValidation;
import com.lantanagroup.link.validation.records.ShadowCompareEvent;
import com.lantanagroup.link.validation.records.ShadowFindingDto;
import com.lantanagroup.link.validation.records.ValidationComplete;
import com.lantanagroup.link.validation.repositories.CategoryRepository;
import com.lantanagroup.link.validation.repositories.CategoryRuleRepository;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import org.apache.kafka.clients.consumer.ConsumerRecord;
import org.apache.kafka.clients.producer.ProducerRecord;
import org.hl7.fhir.r4.model.Bundle;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.hl7.fhir.instance.model.api.IBaseResource;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.extension.ExtendWith;
import org.mockito.ArgumentCaptor;
import org.mockito.InOrder;
import org.mockito.Mock;
import org.mockito.junit.jupiter.MockitoExtension;
import org.springframework.kafka.core.KafkaTemplate;
import org.springframework.kafka.listener.ConsumerRecordRecoverer;
import org.springframework.kafka.support.SendResult;

import java.io.InputStream;
import java.util.Collections;
import java.util.List;
import java.util.Map;
import java.util.Optional;
import java.util.UUID;
import java.util.concurrent.CompletableFuture;

import static org.junit.jupiter.api.Assertions.*;
import static org.mockito.ArgumentMatchers.*;
import static org.mockito.Mockito.*;

@ExtendWith(MockitoExtension.class)
public class ReadyForValidationConsumerTest {

    private static final String FACILITY_ID = "facility-1";
    private static final String PATIENT_ID = "patient-1";
    private static final String REPORT_ID = "report-1";
    private static final String CORRELATION_ID = "corr-123";
    private static final String PAYLOAD_URI =
            "https://myaccount.blob.core.windows.net/mycontainer/myfile.ndjson";
    private static final String TOPIC = "ready-for-validation";

    @Mock private FhirContext fhirContext;
    @Mock private ReportClient reportClient;
    @Mock private ValidationService validationService;
    @Mock private CategorizationService categorizationService;
    @Mock private ResultRepository resultRepository;
    @Mock private ResultService resultService;
    @Mock private CategoryCountService categoryCountService;
    @Mock private KafkaTemplate<String, ValidationComplete> validationCompleteTemplate;
    @Mock private ValidationMetrics validationMetrics;
    @Mock private BlobStorageService blobStorageService;
    @Mock private ConsumerRecordRecoverer recoverer;
    @Mock private RubricExecutionService rubricExecutionService;
    @Mock private LegacyResultMapper legacyResultMapper;
    @Mock private KafkaTemplate<String, ShadowCompareEvent> shadowCompareEventTemplate;
    @Mock private ShadowFindingsStore shadowFindingsStore;
    @Mock private ReportStatusUpdatedProducer reportStatusUpdatedProducer;
    @Mock private ValidationStageFailurePublisher validationStageFailurePublisher;

    private static final String RUBRIC_ID = "measure-report-submission-v1";

    private ReadyForValidationConsumer consumer;
    private ReadyForValidationConsumer consumerWithoutBlobStorage;
    private ReadyForValidationConsumer consumerWithBridgeEnabled;
    private ReadyForValidationConsumer consumerWithShadowEnabled;
    private ReadyForValidationConsumer consumerWithBridgeAndShadowEnabled;

    // Real instances (no deps); the flag defaults to false so the append path is off by default.
    private PreQualificationConfig preQualificationConfig;
    private PreQualOperationOutcomeBuilder preQualOperationOutcomeBuilder;
    private ObjectMapper objectMapper;

    private Bundle bundle;

    @BeforeEach
    @SuppressWarnings("unchecked")
    void setUp() throws Exception {
        preQualificationConfig = new PreQualificationConfig();
        preQualOperationOutcomeBuilder = new PreQualOperationOutcomeBuilder();
        objectMapper = new ObjectMapper();

        consumer = new ReadyForValidationConsumer(
                fhirContext,
                reportClient,
                validationService,
                categorizationService,
                resultService,
                categoryCountService,
                validationCompleteTemplate,
                validationMetrics,
                Optional.of(blobStorageService),
                preQualificationConfig,
                preQualOperationOutcomeBuilder,
                rubricExecutionService,
                legacyResultMapper,
                objectMapper,
                shadowCompareEventTemplate,
                shadowFindingsStore,
                false,
                RUBRIC_ID,
                false,
                reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        consumerWithoutBlobStorage = new ReadyForValidationConsumer(
                fhirContext,
                reportClient,
                validationService,
                categorizationService,
                resultService,
                categoryCountService,
                validationCompleteTemplate,
                validationMetrics,
                Optional.empty(),
                preQualificationConfig,
                preQualOperationOutcomeBuilder,
                rubricExecutionService,
                legacyResultMapper,
                objectMapper,
                shadowCompareEventTemplate,
                shadowFindingsStore,
                false,
                RUBRIC_ID,
                false,
                reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        consumerWithBridgeEnabled = new ReadyForValidationConsumer(
                fhirContext,
                reportClient,
                validationService,
                categorizationService,
                resultService,
                categoryCountService,
                validationCompleteTemplate,
                validationMetrics,
                Optional.of(blobStorageService),
                preQualificationConfig,
                preQualOperationOutcomeBuilder,
                rubricExecutionService,
                legacyResultMapper,
                objectMapper,
                shadowCompareEventTemplate,
                shadowFindingsStore,
                true,
                RUBRIC_ID,
                false,
                reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        consumerWithShadowEnabled = new ReadyForValidationConsumer(
                fhirContext,
                reportClient,
                validationService,
                categorizationService,
                resultService,
                categoryCountService,
                validationCompleteTemplate,
                validationMetrics,
                Optional.of(blobStorageService),
                preQualificationConfig,
                preQualOperationOutcomeBuilder,
                rubricExecutionService,
                legacyResultMapper,
                objectMapper,
                shadowCompareEventTemplate,
                shadowFindingsStore,
                false,
                RUBRIC_ID,
                true,
                reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        consumerWithBridgeAndShadowEnabled = new ReadyForValidationConsumer(
                fhirContext,
                reportClient,
                validationService,
                categorizationService,
                resultService,
                categoryCountService,
                validationCompleteTemplate,
                validationMetrics,
                Optional.of(blobStorageService),
                preQualificationConfig,
                preQualOperationOutcomeBuilder,
                rubricExecutionService,
                legacyResultMapper,
                objectMapper,
                shadowCompareEventTemplate,
                shadowFindingsStore,
                true,
                RUBRIC_ID,
                true,
                reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        bundle = new Bundle();

        // Default send stub: succeeds synchronously
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        lenient().when(validationCompleteTemplate.send(any(ProducerRecord.class))).thenReturn(future);
        lenient().when(future.get()).thenReturn(null);

        // Default shadow-event send stub: a real, already-completed future so whenComplete(...) runs inline.
        lenient().when(shadowCompareEventTemplate.send(any(ProducerRecord.class)))
                .thenReturn(CompletableFuture.completedFuture(null));
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> buildRecord(String payloadUri) {
        return buildRecord(payloadUri, false);
    }

    private ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> buildRecord(
            String payloadUri, boolean withCorrelationId) {
        ReadyForValidation.Key key = new ReadyForValidation.Key();
        key.setFacilityId(FACILITY_ID);

        ReadyForValidation value = new ReadyForValidation();
        value.setPatientId(PATIENT_ID);
        value.setReportTrackingId(REPORT_ID);
        value.setPayloadUri(payloadUri);

        ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record =
                new ConsumerRecord<>(TOPIC, 0, 0L, key, value);

        if (withCorrelationId) {
            record.headers().add(Headers.CORRELATION_ID, Headers.getBytes(CORRELATION_ID));
        }
        return record;
    }

    /** Stubs reportClient to return a PatientSubmissionModel containing the shared bundle. */
    private void stubRestRetrieval() throws Exception {
        PatientSubmissionModel model = new PatientSubmissionModel();
        model.setBundle(bundle);
        when(reportClient.getSubmissionModel(FACILITY_ID, PATIENT_ID, REPORT_ID)).thenReturn(model);
    }

    /** Creates a Result with the given Category already populated (not null). */
    private Result resultWithCategories(List<Category> categories) {
        Result result = new Result();
        result.setCategories(categories);
        return result;
    }

    private Category categoryWithAcceptable(boolean acceptable) {
        Category category = new Category();
        category.setId(acceptable ? "acceptable-cat" : "unacceptable-cat");
        category.setAcceptable(acceptable);
        return category;
    }

    private Category categoryWithSubmit(boolean submit) {
        Category category = new Category();
        category.setId(submit ? "submitted-cat" : "non-submitted-cat");
        category.setSubmit(submit);
        return category;
    }

    // -------------------------------------------------------------------------
    // Bundle retrieval: Blob Storage
    // -------------------------------------------------------------------------

    @Test
    void process_withPayloadUri_downloadsBundleFromBlobStorage() throws Exception {
        IParser parser = mock(IParser.class);
        when(fhirContext.newNDJsonParser()).thenReturn(parser);
        when(parser.parseResource(eq(Bundle.class), (InputStream) any())).thenReturn(bundle);
        when(blobStorageService.download("myfile.ndjson"))
                .thenReturn(BinaryData.fromBytes(new byte[0]));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService).download("myfile.ndjson");
        verify(reportClient, never()).getSubmissionModel(any(), any(), any());
        verify(validationMetrics, never()).recordReportFetchDuration(anyDouble(), any());
    }

    @Test
    void process_withPerformanceHeader_recordsReportFetchDuration() throws Exception {
        IParser parser = mock(IParser.class);
        when(fhirContext.newNDJsonParser()).thenReturn(parser);
        when(parser.parseResource(eq(Bundle.class), (InputStream) any())).thenReturn(bundle);
        when(blobStorageService.download("myfile.ndjson"))
                .thenReturn(BinaryData.fromBytes(new byte[0]));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record = buildRecord(PAYLOAD_URI);
        record.headers().add(Headers.METRICS_MODE, Headers.getBytes("performance"));
        consumer.process(record);

        verify(validationMetrics).recordReportFetchDuration(anyDouble(), any());
    }

    @Test
    void process_withPayloadUri_parsesDownloadedDataAsNdJson() throws Exception {
        IParser parser = mock(IParser.class);
        when(fhirContext.newNDJsonParser()).thenReturn(parser);
        when(parser.parseResource(eq(Bundle.class), (InputStream) any())).thenReturn(bundle);
        when(blobStorageService.download(anyString()))
                .thenReturn(BinaryData.fromBytes(new byte[0]));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(parser).parseResource(eq(Bundle.class), (InputStream) any());
    }

    // -------------------------------------------------------------------------
    // Bundle retrieval: REST fallback
    // -------------------------------------------------------------------------

    @Test
    void process_withNullPayloadUri_fetchesBundleViaRest() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verify(reportClient).getSubmissionModel(FACILITY_ID, PATIENT_ID, REPORT_ID);
        verify(blobStorageService, never()).download(anyString());
    }

    @Test
    void process_withPayloadUriButNoBlobService_fetchesBundleViaRest() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumerWithoutBlobStorage.process(buildRecord(PAYLOAD_URI));

        verify(reportClient).getSubmissionModel(FACILITY_ID, PATIENT_ID, REPORT_ID);
        verify(blobStorageService, never()).download(anyString());
    }

    @Test
    void process_reportClientThrows_exceptionPropagates() {
        RuntimeException cause = new RuntimeException("REST error");
        when(reportClient.getSubmissionModel(FACILITY_ID, PATIENT_ID, REPORT_ID)).thenThrow(cause);

        RuntimeException thrown = assertThrows(RuntimeException.class,
                () -> consumer.process(buildRecord(null)));

        assertSame(cause, thrown);
    }

    // -------------------------------------------------------------------------
    // Validation and persistence
    // -------------------------------------------------------------------------

    @Test
    void process_callsValidationServiceWithBundle() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verify(validationService).validate(bundle, FACILITY_ID, REPORT_ID);
    }

    @Test
    void process_setsContextFieldsOnEachResult() throws Exception {
        Result result = resultWithCategories(Collections.emptyList());
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(null));

        assertEquals(FACILITY_ID, result.getFacilityId());
        assertEquals(PATIENT_ID, result.getPatientId());
        assertEquals(REPORT_ID, result.getReportId());
    }

    @Test
    void process_callsCategorizationServiceWithResults() throws Exception {
        Result result = resultWithCategories(Collections.emptyList());
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(null));

        verify(categorizationService).categorize(List.of(result));
    }

    @Test
    void process_savesOnlyResultsWithSubmitEnabledCategories() throws Exception {
        Result submittedResult = resultWithCategories(List.of(categoryWithSubmit(true)));
        Result nonSubmittedResult = resultWithCategories(List.of(categoryWithSubmit(false)));
        Result uncategorizedResult = resultWithCategories(Collections.emptyList());
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(submittedResult, nonSubmittedResult, uncategorizedResult));

        consumer.process(buildRecord(null));

        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, List.of(submittedResult));
    }

    @Test
    void process_multiCategoryResultWithAnySubmitEnabledCategory_savesResult() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithSubmit(false), categoryWithSubmit(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(null));

        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, List.of(result));
    }

    @Test
    void process_noSubmitEnabledCategories_replacesWithNoResults() throws Exception {
        Result nonSubmittedResult = resultWithCategories(List.of(categoryWithSubmit(false)));
        Result uncategorizedResult = resultWithCategories(Collections.emptyList());
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(nonSubmittedResult, uncategorizedResult));

        consumer.process(buildRecord(null));

        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, List.of());
    }

    @Test
    void process_recordsCountsFromEveryResult() throws Exception {
        Result submittedResult = resultWithCategories(List.of(categoryWithSubmit(true)));
        Result nonSubmittedResult = resultWithCategories(List.of(categoryWithSubmit(false)));
        Result uncategorizedResult = resultWithCategories(Collections.emptyList());
        List<Result> results = List.of(submittedResult, nonSubmittedResult, uncategorizedResult);
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(results);

        consumer.process(buildRecord(null));

        verify(categoryCountService).recordPatientCounts(FACILITY_ID, REPORT_ID, PATIENT_ID, results);
    }

    @Test
    void process_withNoResults_stillRecordsCounts() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verify(categoryCountService).recordPatientCounts(FACILITY_ID, REPORT_ID, PATIENT_ID, Collections.emptyList());
    }

    @Test
    void process_whenRecordingCountsFails_doesNotSaveResults() throws Exception {
        Result submittedResult = resultWithCategories(List.of(categoryWithSubmit(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(submittedResult));
        doThrow(new IllegalStateException("count write failed"))
                .when(categoryCountService)
                .recordPatientCounts(any(), any(), any(), anyList());

        assertThrows(IllegalStateException.class, () -> consumer.process(buildRecord(null)));

        verify(resultService, never()).replacePatientResults(any(), any(), any(), anyList());
    }

    @Test
    void process_withNoResults_stillCategorizesAndReplacesWithNoResults() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verify(categorizationService).categorize(Collections.emptyList());
        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, Collections.emptyList());
    }

    @Test
    void process_inactiveCodeResult_isCategorizedAsInactiveCodeAndPersisted() throws Exception {
        // Wire a real CategorizationService backed by the shipped categories.json so this exercises the
        // actual message -> inactive_code category -> persistence path for an inactive-code finding.
        CategoryRepository categoryRepository = mock(CategoryRepository.class);
        when(categoryRepository.findAll()).thenReturn(CategoryFixtures.loadShippedCategories());
        CategorizationService realCategorizationService = new CategorizationService(
                new ObjectMapper(), categoryRepository, mock(CategoryRuleRepository.class), resultRepository);

        ReadyForValidationConsumer consumerWithRealCategorization = new ReadyForValidationConsumer(
                fhirContext, reportClient, validationService, realCategorizationService, resultService,
                categoryCountService, validationCompleteTemplate, validationMetrics, Optional.of(blobStorageService),
                preQualificationConfig, preQualOperationOutcomeBuilder, rubricExecutionService,
                legacyResultMapper, objectMapper, shadowCompareEventTemplate, shadowFindingsStore, false, RUBRIC_ID,
                false, reportStatusUpdatedProducer, validationStageFailurePublisher, recoverer);

        Result inactiveResult = new Result();
        inactiveResult.setMessage("The concept '423666004' has a status of inactive and its use should be reviewed.");
        inactiveResult.setExpression("Bundle.entry[0].resource.ofType(Encounter).type[0].coding[0]");
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(inactiveResult));

        consumerWithRealCategorization.process(buildRecord(null));

        assertTrue(
                inactiveResult.getCategories().stream().anyMatch(c -> "missing_active_encounter_type_code".equals(c.getId())),
                "Inactive-code result should be categorized as inactive_code");
        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, List.of(inactiveResult));
    }

    // -------------------------------------------------------------------------
    // ValidationComplete production
    // -------------------------------------------------------------------------

    @Test
    @SuppressWarnings("unchecked")
    void process_allAcceptableCategories_producesValidationCompleteWithValidTrue() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithAcceptable(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        assertTrue(captor.getValue().value().isValid());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_anyUnacceptableCategory_producesValidationCompleteWithValidFalse() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithAcceptable(false)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        assertFalse(captor.getValue().value().isValid());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_noResults_producesValidationCompleteWithValidTrue() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        assertTrue(captor.getValue().value().isValid());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_validationCompleteContainsPatientIdAndReportId() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        ValidationComplete vc = captor.getValue().value();
        assertEquals(PATIENT_ID, vc.getPatientId());
        assertEquals(REPORT_ID, vc.getReportTrackingId());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_validationCompleteKeyIsSetToFacilityId() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        assertEquals(FACILITY_ID, captor.getValue().key());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_kafkaSendThrows_throwsRuntimeExceptionWithMessage() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(any(ProducerRecord.class))).thenReturn(future);
        when(future.get()).thenThrow(new RuntimeException("broker unavailable"));

        RuntimeException thrown = assertThrows(RuntimeException.class,
                () -> consumer.process(buildRecord(null)));

        assertTrue(thrown.getMessage().contains("Failed to produce ValidationComplete message"));
        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), any(), anyLong(), eq(true), eq(0L), any());
        verify(reportStatusUpdatedProducer, never()).publishFailure(
                any(), any(), any(), any(), any(), any());
        verify(validationStageFailurePublisher).noteFailedAttempt(anyLong());
    }

    @Test
    void process_publishesStatusBeforeValidationComplete() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null, true));

        InOrder order = inOrder(reportStatusUpdatedProducer, validationCompleteTemplate);
        order.verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), eq(CORRELATION_ID), anyLong(), eq(true), eq(0L), any());
        order.verify(validationCompleteTemplate).send(any(ProducerRecord.class));
    }

    @Test
    void process_statusSendFails_doesNotSendValidationComplete() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        doThrow(new RuntimeException("broker down")).when(reportStatusUpdatedProducer).publishSuccess(
                any(), any(), any(), anyLong(), anyBoolean(), anyLong(), any());

        RuntimeException thrown = assertThrows(RuntimeException.class,
                () -> consumer.process(buildRecord(null, true)));

        assertEquals("broker down", thrown.getMessage());
        verify(validationCompleteTemplate, never()).send(any(ProducerRecord.class));
        verify(reportStatusUpdatedProducer, never()).publishFailure(
                any(), any(), any(), any(), any(), any());
        verify(validationStageFailurePublisher).noteFailedAttempt(anyLong());
    }

    // -------------------------------------------------------------------------
    // ReportStatusUpdated
    // -------------------------------------------------------------------------

    @Test
    void process_allAcceptableCategories_publishesPassedStatus() throws Exception {
        Result acceptable = resultWithCategories(List.of(categoryWithAcceptable(true)));
        Result uncategorized = new Result();
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID))
                .thenReturn(List.of(acceptable, uncategorized));

        consumer.process(buildRecord(null, true));

        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID),
                eq(PATIENT_ID),
                eq(CORRELATION_ID),
                anyLong(),
                eq(true),
                eq(2L),
                any());
    }

    @Test
    void process_mixedCategories_publishesFailedOutcomeAndCountsEveryResult() throws Exception {
        Result acceptable = resultWithCategories(List.of(categoryWithAcceptable(true)));
        Result unacceptable = resultWithCategories(List.of(categoryWithAcceptable(false)));
        Result uncategorized = new Result();
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID))
                .thenReturn(List.of(acceptable, unacceptable, uncategorized));

        consumer.process(buildRecord(null, true));

        // Uncategorized results do not fail the legacy gate, but an unacceptable category does.
        // messageCount still includes the acceptable, unacceptable, and uncategorized results.
        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID),
                eq(PATIENT_ID),
                eq(CORRELATION_ID),
                anyLong(),
                eq(false),
                eq(3L),
                any());
    }

    @Test
    void process_blankCorrelationHeader_usesCorrelationIdFromTheKey() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record = buildRecord(null, false);
        record.headers().add(Headers.CORRELATION_ID, Headers.getBytes("   "));
        record.key().setCorrelationId(CORRELATION_ID);

        consumer.process(record);

        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), eq(CORRELATION_ID), anyLong(), eq(true), eq(0L), any());
    }

    @Test
    void process_missingCorrelationHeader_usesCorrelationIdFromTheKey() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        ConsumerRecord<ReadyForValidation.Key, ReadyForValidation> record = buildRecord(null, false);
        record.key().setCorrelationId(CORRELATION_ID);

        consumer.process(record);

        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), eq(CORRELATION_ID), anyLong(), eq(true), eq(0L), any());
    }

    @Test
    void process_noResults_publishesPassedStatusWithZeroMessages() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null, true));

        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), eq(CORRELATION_ID), anyLong(), eq(true), eq(0L), any());
    }

    @Test
    void process_validationThrows_publishesNothingAndRethrows() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID))
                .thenThrow(new IllegalStateException("database unavailable"));

        IllegalStateException thrown = assertThrows(IllegalStateException.class,
                () -> consumer.process(buildRecord(null, true)));

        assertEquals("database unavailable", thrown.getMessage());
        verify(reportStatusUpdatedProducer, never()).publishFailure(
                any(), any(), any(), any(), any(), any());
        verify(reportStatusUpdatedProducer, never()).publishSuccess(
                any(), any(), any(), anyLong(), anyBoolean(), anyLong(), any());
        verify(validationCompleteTemplate, never()).send(any(ProducerRecord.class));
        verify(validationStageFailurePublisher).noteFailedAttempt(anyLong());
    }

    @Test
    void process_bridgeUnacceptable_publishesPassedFalseEvenWhenCategoriesAreAcceptable() throws Exception {
        stubRestRetrieval();
        Result mapped = resultWithCategories(List.of(categoryWithAcceptable(true)));
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), eq(bundle), eq(true), eq(CORRELATION_ID)))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(List.of(mapped), RubricResultStatus.UNACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null, true));

        verify(reportStatusUpdatedProducer).publishSuccess(
                eq(REPORT_ID), eq(PATIENT_ID), eq(CORRELATION_ID), anyLong(), eq(false), eq(1L), any());
    }

    // -------------------------------------------------------------------------
    // Correlation ID header propagation
    // -------------------------------------------------------------------------

    @Test
    @SuppressWarnings("unchecked")
    void process_withCorrelationId_includesCorrelationIdHeaderInProducedRecord() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null, true));

        org.apache.kafka.common.header.Header header =
                captor.getValue().headers().lastHeader(Headers.CORRELATION_ID);
        assertNotNull(header, "Expected correlation ID header to be present");
        assertEquals(CORRELATION_ID, Headers.getString(header.value()));
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_withoutCorrelationId_doesNotIncludeCorrelationIdHeader() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null, false));

        assertNull(captor.getValue().headers().lastHeader(Headers.CORRELATION_ID));
    }

    // -------------------------------------------------------------------------
    // Metrics
    // -------------------------------------------------------------------------

    @Test
    void process_alwaysRecordsMetrics() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verify(validationMetrics).addToValidationCounter(any());
        verify(validationMetrics).recordValidationDuration(anyDouble(), any());
    }

    @Test
    void process_recordsIssueMetricsAfterCategorize() throws Exception {
        Result result = new Result();
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));
        doAnswer(invocation -> {
            result.setCategories(List.of(categoryWithAcceptable(true)));
            return null;
        }).when(categorizationService).categorize(any());

        consumer.process(buildRecord(null));

        // addIssueMetrics always emits all three buckets; categorize makes this result acceptable.
        verify(validationMetrics).addIssues(eq("acceptable"), eq(1L), any());
        verify(validationMetrics).addIssues(eq("uncategorized"), eq(0L), any());
        verify(validationMetrics).addIssues(eq("unacceptable"), eq(0L), any());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_nullCategories_stillProducesValidationComplete() throws Exception {
        Result result = new Result();
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumer.process(buildRecord(null));

        assertNotNull(captor.getValue().value());
        assertTrue(captor.getValue().value().isValid());
    }

    // -------------------------------------------------------------------------
    // Pre-qualification OperationOutcome append
    // -------------------------------------------------------------------------

    /** Stubs the blob download path so the bundle is retrieved from ABS (not REST). */
    private void stubBlobDownload() {
        IParser parser = mock(IParser.class);
        when(fhirContext.newNDJsonParser()).thenReturn(parser);
        when(parser.parseResource(eq(Bundle.class), (InputStream) any())).thenReturn(bundle);
        when(blobStorageService.download("myfile.ndjson")).thenReturn(BinaryData.fromBytes(new byte[0]));
    }

    @Test
    void process_flagOn_submittedFindings_appendsOperationOutcomeToSameBlob() throws Exception {
        preQualificationConfig.setWritePreQualOperationOutcome(true);
        stubBlobDownload();

        IParser jsonParser = mock(IParser.class);
        when(fhirContext.newJsonParser()).thenReturn(jsonParser);
        when(jsonParser.encodeResourceToString(any()))
                .thenReturn("{\"resourceType\":\"OperationOutcome\"}");

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        result.setMessage("Code is inactive.");
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService).appendResource("myfile.ndjson", "{\"resourceType\":\"OperationOutcome\"}");
    }

    @Test
    void process_flagOff_submittedFindings_doesNotAppend() throws Exception {
        stubBlobDownload(); // flag defaults to false

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService, never()).appendResource(anyString(), anyString());
    }

    @Test
    void process_flagOn_noSubmittedFindings_doesNotAppend() throws Exception {
        preQualificationConfig.setWritePreQualOperationOutcome(true);
        stubBlobDownload();

        Result result = resultWithCategories(List.of(categoryWithSubmit(false)));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService, never()).appendResource(anyString(), anyString());
    }

    @Test
    void process_flagOn_bundleAlreadyHasPreQualOperationOutcome_doesNotAppendAgain() throws Exception {
        // Replay: AsyncListener acknowledges the offset even when process() throws, so a failure after the
        // append (producing ValidationComplete, say) routes the record to the retry topic and process()
        // runs again. The re-read bundle then already contains the OperationOutcome we appended, and we
        // must not append a second one.
        preQualificationConfig.setWritePreQualOperationOutcome(true);

        org.hl7.fhir.r4.model.OperationOutcome existing = new org.hl7.fhir.r4.model.OperationOutcome();
        existing.addExtension(new org.hl7.fhir.r4.model.Extension(
                PreQualOperationOutcomeBuilder.OO_TOTAL_URL, new org.hl7.fhir.r4.model.IntegerType(1)));
        bundle.addEntry().setResource(existing);

        stubBlobDownload();

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        result.setMessage("Code is inactive.");
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService, never()).appendResource(anyString(), anyString());
    }

    @Test
    void process_flagOn_bundleHasUnrelatedOperationOutcome_stillAppends() throws Exception {
        // An OperationOutcome without the oo-total extension must not be mistaken for ours and
        // suppress the append.
        preQualificationConfig.setWritePreQualOperationOutcome(true);

        org.hl7.fhir.r4.model.OperationOutcome unrelated = new org.hl7.fhir.r4.model.OperationOutcome();
        unrelated.addIssue().setDiagnostics("Unrelated operation outcome");
        bundle.addEntry().setResource(unrelated);

        stubBlobDownload();

        IParser jsonParser = mock(IParser.class);
        when(fhirContext.newJsonParser()).thenReturn(jsonParser);
        when(jsonParser.encodeResourceToString(any())).thenReturn("{\"resourceType\":\"OperationOutcome\"}");

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        result.setMessage("Code is inactive.");
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService).appendResource("myfile.ndjson", "{\"resourceType\":\"OperationOutcome\"}");
    }

    @Test
    void process_flagOn_noBlobService_doesNotAppend() throws Exception {
        preQualificationConfig.setWritePreQualOperationOutcome(true);
        stubRestRetrieval(); // no blob service -> bundle comes via REST, append is skipped

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumerWithoutBlobStorage.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService, never()).appendResource(anyString(), anyString());
    }

    @Test
    void process_flagOn_nullPayloadUri_doesNotAppend() throws Exception {
        // Blob storage IS configured here, unlike the test above; only the payloadUri is missing. This
        // covers the second operand of the append guard on its own - drop it and BlobUrlParts.parse(null)
        // throws, so the two operands need separate coverage.
        preQualificationConfig.setWritePreQualOperationOutcome(true);
        stubRestRetrieval(); // no payload URI -> bundle comes via REST

        Result result = resultWithCategories(List.of(categoryWithSubmit(true)));
        result.setMessage("Code is inactive.");
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        consumer.process(buildRecord(null));

        verify(blobStorageService, never()).appendResource(anyString(), anyString());
    }

    // -------------------------------------------------------------------------
    // Rubric bridge (ADR-0003 step 2)
    // -------------------------------------------------------------------------

    @Test
    void process_bridgeEnabled_callsRubricEngineInsteadOfLegacyValidation() throws Exception {
        stubRestRetrieval();
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.ACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        verify(rubricExecutionService).evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull());
        verify(validationService, never()).validate(any(), any(), any());
        verify(categorizationService, never()).categorize(any());
    }

    @Test
    void process_bridgeEnabled_requestCarriesSubjectIdentifiers() throws Exception {
        stubRestRetrieval();
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        ArgumentCaptor<SubjectDto> captor = ArgumentCaptor.forClass(SubjectDto.class);
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), captor.capture(), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.ACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        assertEquals(FACILITY_ID, captor.getValue().getFacilityId());
        assertEquals(PATIENT_ID, captor.getValue().getPatientId());
        assertEquals(REPORT_ID, captor.getValue().getReportId());
    }

    @Test
    void process_bridgeEnabled_replacesMappedPatientResults() throws Exception {
        stubRestRetrieval();
        Result mapped = resultWithCategories(List.of(categoryWithAcceptable(true)));
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(List.of(mapped), RubricResultStatus.ACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, List.of(mapped));
    }

    @Test
    void process_bridgeEnabled_recordsCheckCountsBeforeSavingResults() throws Exception {
        stubRestRetrieval();
        List<FindingDto> findings = List.of(FindingDto.builder()
                .checkId("diagnosticreport-category-required")
                .severity(Severity.ERROR)
                .build());
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                .rubricId("bare-minimum-requirements")
                .rubricVersion("1.3.1")
                .findings(findings)
                .build();
        RubricCheck check = new RubricCheck();
        check.setCheckLocalId("diagnosticreport-category-required");
        check.setSeverityOverride(Severity.ERROR);
        check.setParametersJson("{\"failureMessage\":\"Missing category.\"}");
        when(rubricExecutionService.evaluate(
                eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(rubricExecutionService.resolveChecks("bare-minimum-requirements", "1.3.1")).thenReturn(List.of(check));
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.UNACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        InOrder order = inOrder(categoryCountService, resultService);
        order.verify(categoryCountService).recordPatientCheckCounts(FACILITY_ID, REPORT_ID, PATIENT_ID, findings,
                Map.of("diagnosticreport-category-required", new RubricCheckInfo(Severity.ERROR, "Missing category.")));
        order.verify(resultService).replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, Collections.emptyList());
        verify(categoryCountService, never()).recordPatientCounts(any(), any(), any(), anyList());
    }

    @Test
    void process_bridgeEnabled_whenRecordingCheckCountsFails_doesNotSaveResults() throws Exception {
        stubRestRetrieval();
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        when(rubricExecutionService.evaluate(
                eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.ACCEPTABLE));
        doThrow(new IllegalStateException("count write failed"))
                .when(categoryCountService)
                .recordPatientCheckCounts(any(), any(), any(), any(), any());

        assertThrows(IllegalStateException.class, () -> consumerWithBridgeEnabled.process(buildRecord(null)));

        verify(resultService, never()).replacePatientResults(any(), any(), any(), anyList());
    }

    // -------------------------------------------------------------------------
    // Rubric bridge: isValid derived from the rubric interpretation
    // -------------------------------------------------------------------------

    /**
     * Runs the bridge path with the rubric engine mapped to {@code outcome} and returns the
     * ValidationComplete that was produced, so the isValid derivation can be asserted directly.
     */
    @SuppressWarnings("unchecked")
    private ValidationComplete captureBridgeValidationComplete(BridgeOutcome outcome) throws Exception {
        stubRestRetrieval();
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID)).thenReturn(outcome);

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(captor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        consumerWithBridgeEnabled.process(buildRecord(null));
        return captor.getValue().value();
    }

    @Test
    void process_bridgeEnabled_recordsCountsFromEveryMappedResult() throws Exception {
        stubRestRetrieval();

        Result submittedResult = resultWithCategories(
                List.of(categoryWithSubmit(true)));
        Result nonSubmittedResult = resultWithCategories(
                List.of(categoryWithSubmit(false)));
        Result uncategorizedResult = resultWithCategories(
                Collections.emptyList());

        List<Result> results = List.of(
                submittedResult, nonSubmittedResult, uncategorizedResult);

        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();

        when(rubricExecutionService.evaluate(
                eq(RUBRIC_ID), isNull(), any(SubjectDto.class),
                any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);

        when(legacyResultMapper.toResults(
                envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(
                        results, RubricResultStatus.ACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        var ordered = inOrder(categoryCountService, resultService);

        ordered.verify(categoryCountService)
                .recordPatientCounts(FACILITY_ID, REPORT_ID, PATIENT_ID, results);

        ordered.verify(resultService)
                .replacePatientResults(FACILITY_ID, REPORT_ID, PATIENT_ID, results);
    }

    @Test
    void process_bridgeEnabled_withNoResults_stillRecordsCounts() throws Exception {
        stubRestRetrieval();

        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();

        when(rubricExecutionService.evaluate(
                eq(RUBRIC_ID), isNull(), any(SubjectDto.class),
                any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);

        when(legacyResultMapper.toResults(
                envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(
                        Collections.emptyList(), RubricResultStatus.ACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(null));

        verify(categoryCountService).recordPatientCounts(
                FACILITY_ID, REPORT_ID, PATIENT_ID, Collections.emptyList());
    }

    @Test
    void process_bridgeEnabled_whenRecordingCountsFails_doesNotSaveResults() throws Exception {
        stubRestRetrieval();

        Result mapped = resultWithCategories(
                List.of(categoryWithSubmit(true)));

        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().build();

        when(rubricExecutionService.evaluate(
                eq(RUBRIC_ID), isNull(), any(SubjectDto.class),
                any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);

        when(legacyResultMapper.toResults(
                envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(
                        List.of(mapped), RubricResultStatus.ACCEPTABLE));

        doThrow(new IllegalStateException("count write failed"))
                .when(categoryCountService)
                .recordPatientCounts(any(), any(), any(), anyList());

        assertThrows(IllegalStateException.class,
                () -> consumerWithBridgeEnabled.process(buildRecord(null)));

        verify(resultService, never())
                .replacePatientResults(any(), any(), any(), anyList());
    }

    @Test
    void process_bridgeEnabled_acceptableStatus_producesValidTrue() throws Exception {
        assertTrue(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(), RubricResultStatus.ACCEPTABLE)).isValid());
    }

    @Test
    void process_bridgeEnabled_acceptableWithWarningsStatus_producesValidTrue() throws Exception {
        assertTrue(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(), RubricResultStatus.ACCEPTABLE_WITH_WARNINGS)).isValid());
    }

    @Test
    void process_bridgeEnabled_inconclusiveStatus_producesValidTrue() throws Exception {
        // An unresolvable-binding "not-evaluated" verdict is neutral, not a data failure -> still valid.
        assertTrue(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(), RubricResultStatus.INCONCLUSIVE)).isValid());
    }

    @Test
    void process_bridgeEnabled_unacceptableStatus_producesValidFalse() throws Exception {
        // Fails even though the mapped result carries an "acceptable" category, proving the gate now
        // follows the rubric status rather than the legacy category rollup.
        Result mapped = resultWithCategories(List.of(categoryWithAcceptable(true)));
        assertFalse(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(mapped), RubricResultStatus.UNACCEPTABLE)).isValid());
    }

    @Test
    void process_bridgeEnabled_nullStatus_fallsBackToCategoryRollup() throws Exception {
        // No rubric status (e.g. a bridge run with no findings) -> fall back to the category rollup.
        Result unacceptable = resultWithCategories(List.of(categoryWithAcceptable(false)));
        assertFalse(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(unacceptable), null)).isValid());

        Result acceptable = resultWithCategories(List.of(categoryWithAcceptable(true)));
        assertTrue(captureBridgeValidationComplete(
                new BridgeOutcome(List.of(acceptable), null)).isValid());
    }

    // -------------------------------------------------------------------------
    // Shadow-run (ADR-0003 shadow-compare)
    // -------------------------------------------------------------------------

    @Test
    void process_shadowDisabled_neverPublishesShadowCompareEvent() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());

        consumer.process(buildRecord(null));

        verifyNoInteractions(shadowCompareEventTemplate);
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEnabledBridgeOff_publishesEventWithRanNewEngineFalse() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithAcceptable(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));

        ArgumentCaptor<ProducerRecord<String, ShadowCompareEvent>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        when(shadowCompareEventTemplate.send(captor.capture()))
                .thenReturn(CompletableFuture.completedFuture(null));

        consumerWithShadowEnabled.process(buildRecord(null, true));

        ShadowCompareEvent event = captor.getValue().value();
        assertFalse(event.isRanNewEngine());
        assertEquals(1, event.getAuthoritativeResult().size());
        assertEquals(Boolean.TRUE, event.getAuthoritativeValid(), "the primary engine's verdict travels with the event");
        assertEquals(FACILITY_ID, captor.getValue().key());
        assertNull(event.getRequestId(), "legacy engine has no request id to share, unlike the rubric engine");
        assertEquals(CORRELATION_ID, event.getCorrelationId(),
                "correlationId read from the ReadyForValidation header must reach the shadow comparison event");
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEnabledBridgeOn_publishesEventWithRanNewEngineTrue() throws Exception {
        stubRestRetrieval();
        UUID rubricRequestId = UUID.randomUUID();
        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder().requestId(rubricRequestId).build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), eq(CORRELATION_ID)))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.ACCEPTABLE));

        ArgumentCaptor<ProducerRecord<String, ShadowCompareEvent>> captor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        when(shadowCompareEventTemplate.send(captor.capture()))
                .thenReturn(CompletableFuture.completedFuture(null));

        consumerWithBridgeAndShadowEnabled.process(buildRecord(null, true));

        ShadowCompareEvent event = captor.getValue().value();
        assertTrue(event.isRanNewEngine());
        assertEquals(Boolean.TRUE, event.getAuthoritativeValid(), "an ACCEPTABLE rubric status is a pass");
        assertEquals(rubricRequestId, event.getRequestId(),
                "the rubric engine's own request id (already on its rubric_result row) should be forwarded as-is");
        assertEquals(CORRELATION_ID, event.getCorrelationId(),
                "correlationId read from the ReadyForValidation header must reach the shadow comparison event");
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEventSendThrowsSynchronously_doesNotPropagateAndValidationCompleteAlreadySent() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        when(shadowCompareEventTemplate.send(any(ProducerRecord.class)))
                .thenThrow(new RuntimeException("broker unavailable"));

        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> vcCaptor =
                ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(vcCaptor.capture())).thenReturn(future);
        when(future.get()).thenReturn(null);

        assertDoesNotThrow(() -> consumerWithShadowEnabled.process(buildRecord(null)));

        assertEquals(PATIENT_ID, vcCaptor.getValue().value().getPatientId());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEventSendFailsAsynchronously_doesNotPropagate() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        CompletableFuture<SendResult<String, ShadowCompareEvent>> failed = new CompletableFuture<>();
        failed.completeExceptionally(new RuntimeException("send failed"));
        when(shadowCompareEventTemplate.send(any(ProducerRecord.class))).thenReturn(failed);

        assertDoesNotThrow(() -> consumerWithShadowEnabled.process(buildRecord(null)));
    }

    // -------------------------------------------------------------------------
    // Shadow findings claim check
    // -------------------------------------------------------------------------

    private static final String FINDINGS_BLOB = "shadow-compare/facility-1/report-1/patient-1/x.json";

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEnabledWithBlobStorage_sendsTheBlobNameInsteadOfTheFindings() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithAcceptable(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));
        when(shadowFindingsStore.store(eq(FACILITY_ID), eq(REPORT_ID), eq(PATIENT_ID), anyList())).thenReturn(FINDINGS_BLOB);
        ArgumentCaptor<ProducerRecord<String, ShadowCompareEvent>> captor = ArgumentCaptor.forClass(ProducerRecord.class);
        when(shadowCompareEventTemplate.send(captor.capture())).thenReturn(CompletableFuture.completedFuture(null));

        consumerWithShadowEnabled.process(buildRecord(null));

        ArgumentCaptor<List<ShadowFindingDto>> stored = ArgumentCaptor.forClass(List.class);
        verify(shadowFindingsStore).store(eq(FACILITY_ID), eq(REPORT_ID), eq(PATIENT_ID), stored.capture());
        assertEquals(1, stored.getValue().size());
        ShadowCompareEvent event = captor.getValue().value();
        assertEquals(FINDINGS_BLOB, event.getAuthoritativeResultBlobName());
        assertNull(event.getAuthoritativeResult(), "the findings travel in the blob, not on the event");
        verify(shadowFindingsStore, never()).delete(any());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_shadowEnabledWithoutBlobStorage_sendsTheFindingsOnTheEvent() throws Exception {
        Result result = resultWithCategories(List.of(categoryWithAcceptable(true)));
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(List.of(result));
        // The store answers null when no blob storage is configured.
        when(shadowFindingsStore.store(any(), any(), any(), anyList())).thenReturn(null);
        ArgumentCaptor<ProducerRecord<String, ShadowCompareEvent>> captor = ArgumentCaptor.forClass(ProducerRecord.class);
        when(shadowCompareEventTemplate.send(captor.capture())).thenReturn(CompletableFuture.completedFuture(null));

        consumerWithShadowEnabled.process(buildRecord(null));

        ShadowCompareEvent event = captor.getValue().value();
        assertNull(event.getAuthoritativeResultBlobName());
        assertEquals(1, event.getAuthoritativeResult().size());
    }

    @Test
    @SuppressWarnings("unchecked")
    void process_findingsUploadFails_skipsTheShadowButStillSendsValidationComplete() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        when(shadowFindingsStore.store(any(), any(), any(), anyList())).thenThrow(new RuntimeException("ABS down"));
        ArgumentCaptor<ProducerRecord<String, ValidationComplete>> vcCaptor = ArgumentCaptor.forClass(ProducerRecord.class);
        CompletableFuture<SendResult<String, ValidationComplete>> future = mock(CompletableFuture.class);
        when(validationCompleteTemplate.send(vcCaptor.capture())).thenReturn(future);

        assertDoesNotThrow(() -> consumerWithShadowEnabled.process(buildRecord(null)));

        assertEquals(PATIENT_ID, vcCaptor.getValue().value().getPatientId());
        verifyNoInteractions(shadowCompareEventTemplate);
    }

    @Test
    void process_shadowSendThrowsSynchronously_deletesTheFindingsBlob() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        when(shadowFindingsStore.store(any(), any(), any(), anyList())).thenReturn(FINDINGS_BLOB);
        when(shadowCompareEventTemplate.send(any(ProducerRecord.class))).thenThrow(new RuntimeException("broker unavailable"));

        assertDoesNotThrow(() -> consumerWithShadowEnabled.process(buildRecord(null)));

        verify(shadowFindingsStore).delete(FINDINGS_BLOB);
    }

    @Test
    void process_shadowSendFailsAsynchronously_keepsTheFindingsBlob() throws Exception {
        stubRestRetrieval();
        when(validationService.validate(bundle, FACILITY_ID, REPORT_ID)).thenReturn(Collections.emptyList());
        when(shadowFindingsStore.store(any(), any(), any(), anyList())).thenReturn(FINDINGS_BLOB);
        CompletableFuture<SendResult<String, ShadowCompareEvent>> failed = new CompletableFuture<>();
        // As at delivery.timeout.ms: the broker may have appended the event and only the acknowledgement was lost.
        failed.completeExceptionally(new org.apache.kafka.common.errors.TimeoutException("Expiring 1 record(s)"));
        when(shadowCompareEventTemplate.send(any(ProducerRecord.class))).thenReturn(failed);

        assertDoesNotThrow(() -> consumerWithShadowEnabled.process(buildRecord(null)));

        // An appended event could still point at the blob, so it is left for the lifecycle rule.
        verify(shadowFindingsStore, never()).delete(any());
    }

    // -------------------------------------------------------------------------
    // Rubric bridge: the pre-qual OperationOutcome is grouped by rubric check
    // -------------------------------------------------------------------------

    private static final String BRIDGE_RUBRIC_ID = "bare-minimum-requirements";
    private static final String BRIDGE_RUBRIC_VERSION = "1.3.1";
    private static final String BRIDGE_CHECK_ID = "diagnosticreport-category-required";

    /**
     * Runs the bridge with the pre-qual flag on and one failed finding for {@link #BRIDGE_CHECK_ID}, and returns
     * the OperationOutcome handed to the encoder for the append.
     */
    private OperationOutcome captureBridgeOperationOutcome() throws Exception {
        preQualificationConfig.setWritePreQualOperationOutcome(true);
        stubBlobDownload();
        IParser jsonParser = mock(IParser.class);
        when(fhirContext.newJsonParser()).thenReturn(jsonParser);
        ArgumentCaptor<IBaseResource> encoded = ArgumentCaptor.forClass(IBaseResource.class);
        when(jsonParser.encodeResourceToString(encoded.capture()))
                .thenReturn("{\"resourceType\":\"OperationOutcome\"}");

        ValidationResultEnvelope envelope = ValidationResultEnvelope.builder()
                .rubricId(BRIDGE_RUBRIC_ID)
                .rubricVersion(BRIDGE_RUBRIC_VERSION)
                .findings(List.of(FindingDto.builder()
                        .checkId(BRIDGE_CHECK_ID)
                        .severity(Severity.ERROR)
                        .location("DiagnosticReport/dr-1")
                        .build()))
                .build();
        when(rubricExecutionService.evaluate(eq(RUBRIC_ID), isNull(), any(SubjectDto.class), any(Bundle.class), eq(true), isNull()))
                .thenReturn(envelope);
        when(legacyResultMapper.toResults(envelope, FACILITY_ID, PATIENT_ID, REPORT_ID))
                .thenReturn(new BridgeOutcome(Collections.emptyList(), RubricResultStatus.UNACCEPTABLE));

        consumerWithBridgeEnabled.process(buildRecord(PAYLOAD_URI));

        verify(blobStorageService).appendResource("myfile.ndjson", "{\"resourceType\":\"OperationOutcome\"}");
        return (OperationOutcome) encoded.getValue();
    }

    @Test
    void process_bridgeEnabledFlagOn_appendsOperationOutcomeGroupedByRubricCheck() throws Exception {
        RubricCheck check = new RubricCheck();
        check.setCheckLocalId(BRIDGE_CHECK_ID);
        check.setSeverityOverride(Severity.ERROR);
        check.setParametersJson("{\"expression\":\"DiagnosticReport.category.exists()\",\"failureMessage\":\"Missing category.\"}");
        when(rubricExecutionService.resolveChecks(BRIDGE_RUBRIC_ID, BRIDGE_RUBRIC_VERSION)).thenReturn(List.of(check));

        OperationOutcome oo = captureBridgeOperationOutcome();

        assertEquals(1, oo.getIssue().size());
        OperationOutcome.OperationOutcomeIssueComponent issue = oo.getIssue().get(0);
        assertEquals(BRIDGE_CHECK_ID, issue.getExtensionByUrl(PreQualOperationOutcomeBuilder.PQ_ISSUE_CAT_URL)
                .getValue().primitiveValue());
        assertEquals("Missing category.", issue.getDetails().getText());
        verify(categorizationService, never()).categorize(any());
        verify(rubricExecutionService).resolveChecks(BRIDGE_RUBRIC_ID, BRIDGE_RUBRIC_VERSION);
    }

    @Test
    void process_bridgeEnabledFlagOn_rubricDetailsOff_appendsWithoutDetails() throws Exception {
        RubricCheck check = new RubricCheck();
        check.setCheckLocalId(BRIDGE_CHECK_ID);
        check.setParametersJson("{\"failureMessage\":\"Missing category.\"}");
        when(rubricExecutionService.resolveChecks(BRIDGE_RUBRIC_ID, BRIDGE_RUBRIC_VERSION)).thenReturn(List.of(check));
        preQualificationConfig.setWriteRubricDetailsInOperationOutcome(false);

        OperationOutcome oo = captureBridgeOperationOutcome();

        assertEquals(1, oo.getIssue().size());
        assertFalse(oo.getIssue().get(0).hasDetails());
    }

    @Test
    void process_bridgeEnabledFlagOn_checksCannotBeLoaded_stillAppendsWithoutDetails() throws Exception {
        when(rubricExecutionService.resolveChecks(BRIDGE_RUBRIC_ID, BRIDGE_RUBRIC_VERSION))
                .thenThrow(new IllegalStateException("cache unavailable"));

        OperationOutcome oo = captureBridgeOperationOutcome();

        assertEquals(1, oo.getIssue().size());
        assertFalse(oo.getIssue().get(0).hasDetails());
    }

    @Test
    void process_bridgeEnabledFlagOn_unreadableCheckParameters_stillAppendsWithoutDetails() throws Exception {
        RubricCheck check = new RubricCheck();
        check.setCheckLocalId(BRIDGE_CHECK_ID);
        check.setParametersJson("{not json");
        when(rubricExecutionService.resolveChecks(BRIDGE_RUBRIC_ID, BRIDGE_RUBRIC_VERSION)).thenReturn(List.of(check));

        OperationOutcome oo = captureBridgeOperationOutcome();

        assertFalse(oo.getIssue().get(0).hasDetails());
    }
}
