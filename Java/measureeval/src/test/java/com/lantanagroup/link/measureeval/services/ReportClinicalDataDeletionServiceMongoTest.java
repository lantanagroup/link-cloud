package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.RetentionSettings;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.Resource;
import com.lantanagroup.link.measureeval.exceptions.DatabaseThrottledException;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import org.bson.Document;
import org.hl7.fhir.r4.model.ResourceType;
import org.junit.jupiter.api.AfterAll;
import org.junit.jupiter.api.BeforeAll;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.params.ParameterizedTest;
import org.junit.jupiter.params.provider.ValueSource;
import org.springframework.data.mongodb.core.query.Query;
import org.testcontainers.containers.GenericContainer;
import org.testcontainers.junit.jupiter.Container;
import org.testcontainers.junit.jupiter.Testcontainers;

import java.time.Duration;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Date;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.CancellationException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertInstanceOf;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;
import static org.springframework.data.mongodb.core.query.Criteria.where;
import static org.springframework.data.mongodb.core.query.Query.query;

@Testcontainers
class ReportClinicalDataDeletionServiceMongoTest {
    private static final String FACILITY = "Hospital1";
    private static final String REPORT_A = "0b7e3f52-9c1d-4e8a-b2f6-71a4c5d9e803";
    private static final String REPORT_B = "c3d94a17-5e2b-4f60-8d1a-9b7e2f4c6a05";

    private static final int THROTTLED = 16500;
    private static final int UNAUTHORIZED = 13;

    @Container
    private static final GenericContainer<?> MONGO = MongoTestDatabase.container();

    private static MongoTestDatabase database;

    private final List<Long> sleeps = new ArrayList<>();
    private ReportClinicalDataDeletionService service;

    @BeforeAll
    static void connect() {
        database = new MongoTestDatabase(MONGO);
    }

    @AfterAll
    static void disconnect() {
        database.close();
    }

    @BeforeEach
    void setUp() {
        database.reset();
        new IndexCreator(database.template).contextRefreshed();
        service = service(500, 100);
    }

    /** Tries a throttled call three times, and records the waits instead of waiting. */
    private ReportClinicalDataDeletionService service(int deleteBatchSize, int correlationPageSize) {
        RetentionSettings settings =
                new RetentionSettings(deleteBatchSize, correlationPageSize, 3, Duration.ofSeconds(30));
        return new ReportClinicalDataDeletionService(
                database.template, new CosmosThrottle(settings, sleeps::add), settings);
    }

    // ---- Which resources go

    @Test
    void onlyTheReportsOwnResourcesAreDeleted() {
        store(FACILITY, "a-1", 3, REPORT_A);
        store(FACILITY, "a-2", 2, REPORT_A);
        store(FACILITY, "b-1", 4, REPORT_B);
        store("Hospital2", "a-1", 5, REPORT_B);

        assertEquals(5, scrub(REPORT_A));

        assertEquals(0, resources(FACILITY, "a-1"));
        assertEquals(0, resources(FACILITY, "a-2"));
        assertEquals(4, resources(FACILITY, "b-1"));
        assertEquals(5, resources("Hospital2", "a-1"), "the same correlation id in another facility");
    }

    @Test
    void reportOfAnotherFacility_isLeftAlone() {
        store("Hospital2", "a-1", 3, REPORT_A);

        assertEquals(0, scrub(REPORT_A));

        assertEquals(3, resources("Hospital2", "a-1"));
        assertNull(status("a-1").getReports().get(0).getClinicalDataRemovedDate());
    }

    @ParameterizedTest
    @ValueSource(ints = {7, 6}) // The last page is part full, then exactly full.
    void everyPageOfStatusDocumentsIsProcessed(int correlations) {
        for (int i = 0; i < correlations; i++) {
            store(FACILITY, "a-" + i, 2, REPORT_A);
        }

        assertEquals(correlations * 2L, service(500, 3).deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
        assertEquals(0, allResources());
    }

    @Test
    void resourcesWithIdsOfAnyType_areDeleted() {
        store(FACILITY, "a-1", 2, REPORT_A);
        // An ObjectId, and a string that looks like one: each must be matched as the type it is.
        Resource generatedId = resource(FACILITY, "a-1");
        generatedId.setId(null);
        database.template.insert(generatedId);
        database.template.getCollection("resource").insertOne(new Document("_id", "65a1b2c3d4e5f60718293a4b")
                .append("facilityId", FACILITY)
                .append("correlationId", "a-1"));

        assertEquals(4, scrub(REPORT_A));
        assertEquals(0, resources(FACILITY, "a-1"));
    }

    @Test
    void statusDocumentWithNoCorrelation_deletesNothing() {
        store(FACILITY, null, 3, REPORT_A);

        assertEquals(0, scrub(REPORT_A));
        assertEquals(3, allResources());
    }

    @Test
    void reportLookup_usesItsIndex() {
        for (int i = 0; i < 200; i++) {
            store(FACILITY, "c-" + i, 0, UUID.randomUUID().toString());
        }
        store(FACILITY, "a-1", 0, REPORT_A);

        Document explained = database.template.getCollection("patientReportingEvaluationStatus")
                .find(new Document("reports.reportTrackingId", REPORT_A).append("facilityId", FACILITY))
                .sort(new Document("_id", 1))
                .limit(100)
                .explain();

        String plan = explained.get("queryPlanner", Document.class).get("winningPlan", Document.class).toJson();
        assertTrue(plan.contains("reports.reportTrackingId_1"), plan);
    }

    // ---- What a scrub keeps

    @Test
    void scrub_keepsTheStatusDocuments_andRecordsTheRemoval() {
        // A report has an entry for each of its report types.
        store(FACILITY, "a-1", 3, REPORT_A, REPORT_A);
        Date before = new Date();

        scrub(REPORT_A);

        PatientReportingEvaluationStatus status = status("a-1");
        assertEquals("patient-a-1", status.getPatientId());
        assertEquals(2, status.getReports().size());
        for (PatientReportingEvaluationStatus.Report report : status.getReports()) {
            assertEquals(REPORT_A, report.getReportTrackingId());
            assertEquals("ACH", report.getReportType());
            assertFalse(report.getClinicalDataRemovedDate().before(before));
        }
    }

    // ---- A correlation that feeds several reports

    @Test
    void sharedCorrelation_keepsItsResourcesUntilTheLastReportIsCleanedUp() {
        store(FACILITY, "shared", 3, REPORT_A, REPORT_B);
        store(FACILITY, "a-1", 2, REPORT_A);

        assertEquals(2, scrub(REPORT_A), "only the correlation nothing else needs");
        assertEquals(3, resources(FACILITY, "shared"));
        assertNotNull(status("shared").getReports().get(0).getClinicalDataRemovedDate());
        assertNull(status("shared").getReports().get(1).getClinicalDataRemovedDate());

        assertEquals(3, scrub(REPORT_B));
        assertEquals(0, resources(FACILITY, "shared"));
    }

    @Test
    void removalDate_isNotMovedByALaterRun() {
        store(FACILITY, "shared", 1, REPORT_A, REPORT_B);
        scrub(REPORT_A);
        Date first = status("shared").getReports().get(0).getClinicalDataRemovedDate();

        scrub(REPORT_A);
        scrub(REPORT_B);

        assertEquals(first, status("shared").getReports().get(0).getClinicalDataRemovedDate());
    }

    // ---- Purge

    @Test
    void purge_deletesAStatusDocumentThatListsNoOtherReport_andCountsIt() {
        store(FACILITY, "a-1", 3, REPORT_A, REPORT_A);

        assertEquals(4, purge(REPORT_A));
        assertNull(status("a-1"));
        assertEquals(0, resources(FACILITY, "a-1"));
        assertEquals(0, purge(REPORT_A));
    }

    @Test
    void purge_takesTheReportOffADocumentAnotherReportIsOn() {
        store(FACILITY, "shared", 3, REPORT_A, REPORT_A, REPORT_B);

        assertEquals(0, purge(REPORT_A));
        assertEquals(List.of(REPORT_B), status("shared").getReports().stream()
                .map(PatientReportingEvaluationStatus.Report::getReportTrackingId).toList());
        assertEquals(3, resources(FACILITY, "shared"));

        assertEquals(4, purge(REPORT_B));
        assertNull(status("shared"));
    }

    @Test
    void purge_afterAScrub_removesTheStatusDocuments() {
        store(FACILITY, "a-1", 3, REPORT_A);

        assertEquals(3, scrub(REPORT_A));
        assertEquals(1, purge(REPORT_A));
        assertNull(status("a-1"));
    }

    /**
     * Purges report B between report A reading their shared status document and taking itself off it, then stops A
     * before it can delete the document.
     */
    @Test
    void purgesOfASharedCorrelationAtOnce_stoppedBeforeTheDocumentIsDeleted_areFinishedByTheNextRun() {
        store(FACILITY, "shared", 3, REPORT_A, REPORT_B);
        RetentionSettings settings = new RetentionSettings(500, 100, 3, Duration.ofSeconds(30));
        CosmosThrottle purgeBWhileWaiting = new CosmosThrottle(settings, millis -> {
            database.stopFailing();
            assertEquals(3, purge(REPORT_B));
            database.failAfter("delete", 0, UNAUTHORIZED);
        });
        ReportClinicalDataDeletionService purgeA =
                new ReportClinicalDataDeletionService(database.template, purgeBWhileWaiting, settings);
        database.failAfter("findAndModify", 1, THROTTLED);

        assertThrows(ReportDataDeletionException.class,
                () -> purgeA.deleteReportData(FACILITY, REPORT_A, RetentionMode.PURGE));
        assertEquals(List.of(REPORT_A), status("shared").getReports().stream()
                .map(PatientReportingEvaluationStatus.Report::getReportTrackingId).toList());

        database.stopFailing();
        assertEquals(1, purge(REPORT_A));
        assertNull(status("shared"));
    }

    // ---- Batches, throttling and failure

    @Test
    void resources_areDeletedInBatches() {
        store(FACILITY, "a-1", 10, REPORT_A);

        assertEquals(10, service(3, 100).deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
        assertEquals(4, database.commandCount("delete"));
    }

    @ParameterizedTest
    @ValueSource(strings = {"delete", "find", "findAndModify"})
    void throttledCall_isRetried_andTheReportCompletes(String command) {
        store(FACILITY, "a-1", 10, REPORT_A);
        database.failNext(command, 2, THROTTLED);

        assertEquals(10, service(3, 100).deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
        assertEquals(0, resources(FACILITY, "a-1"));
        assertEquals(2, sleeps.size());
    }

    @Test
    void deleteThrottledUntilTheTriesRunOut_failsAsThrottled_withWhatWasDeleted() {
        store(FACILITY, "a-1", 10, REPORT_A);
        database.failAfter("delete", 2, THROTTLED);

        ReportDataDeletionException failure = assertThrows(ReportDataDeletionException.class,
                () -> service(3, 100).deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));

        assertInstanceOf(DatabaseThrottledException.class, failure.getCause());
        assertEquals(6, failure.getRecordsDeleted());
        assertTrue(failsTheWholeRequest(failure));
    }

    @Test
    void failurePartWay_isFinishedByTheNextRun() {
        store(FACILITY, "a-1", 7, REPORT_A);
        database.failAfter("delete", 2, UNAUTHORIZED);
        ReportClinicalDataDeletionService inTwos = service(2, 100);

        ReportDataDeletionException failure = assertThrows(ReportDataDeletionException.class,
                () -> inTwos.deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
        assertEquals(4, failure.getRecordsDeleted());
        assertEquals(List.of(), sleeps, "not throttled, so nothing to wait for");
        assertFalse(failsTheWholeRequest(failure));

        database.stopFailing();
        assertEquals(3, inTwos.deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
        assertEquals(0, inTwos.deleteReportData(FACILITY, REPORT_A, RetentionMode.SCRUB));
    }

    @Test
    void purgeStoppedBeforeTheStatusDocumentIsDeleted_isFinishedByTheNextRun() {
        store(FACILITY, "a-1", 3, REPORT_A);
        database.failAfter("delete", 1, UNAUTHORIZED);

        ReportDataDeletionException failure = assertThrows(ReportDataDeletionException.class, () -> purge(REPORT_A));
        assertEquals(3, failure.getRecordsDeleted());
        assertNotNull(status("a-1"));

        database.stopFailing();
        assertEquals(1, purge(REPORT_A));
        assertNull(status("a-1"));
    }

    @ParameterizedTest
    @ValueSource(strings = {"delete", "find", "findAndModify"})
    void lostConnection_failsTheWholeRequest(String command) {
        store(FACILITY, "a-1", 3, REPORT_A);
        database.disconnectOn(command);

        ReportDataDeletionException failure = assertThrows(ReportDataDeletionException.class, () -> scrub(REPORT_A));

        assertTrue(failsTheWholeRequest(failure), () -> "was " + failure.getCause());
    }

    @Test
    void interruptedThread_stops_withoutReportingAFailure() throws InterruptedException {
        store(FACILITY, "a-1", 3, REPORT_A);
        List<Throwable> thrown = new ArrayList<>();
        Thread thread = new Thread(() -> {
            Thread.currentThread().interrupt();
            try {
                scrub(REPORT_A);
            } catch (RuntimeException e) {
                thrown.add(e);
            }
        });
        thread.start();
        thread.join();

        assertInstanceOf(CancellationException.class, thrown.get(0));
        assertEquals(3, resources(FACILITY, "a-1"));
    }

    @Test
    void missingArguments_areRejected() {
        assertThrows(IllegalArgumentException.class, () -> service.deleteReportData(" ", REPORT_A, RetentionMode.SCRUB));
        assertThrows(IllegalArgumentException.class, () -> service.deleteReportData(FACILITY, null, RetentionMode.SCRUB));
        assertThrows(IllegalArgumentException.class, () -> service.deleteReportData(FACILITY, REPORT_A, null));
    }

    /** What the consumer makes of a failure the real driver raised. */
    private boolean failsTheWholeRequest(Throwable failure) {
        RetentionCheckRequestedConsumer consumer = new RetentionCheckRequestedConsumer(service, null, null);
        try {
            return consumer.isRequestWideFailure(failure);
        } finally {
            consumer.close();
        }
    }

    private long scrub(String reportId) {
        return service.deleteReportData(FACILITY, reportId, RetentionMode.SCRUB);
    }

    private long purge(String reportId) {
        return service.deleteReportData(FACILITY, reportId, RetentionMode.PURGE);
    }

    /** A patient's correlation, with one entry per report id given and this many resources. */
    private static void store(String facilityId, String correlationId, int resourceCount, String... reportIds) {
        PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
        status.setFacilityId(facilityId);
        status.setCorrelationId(correlationId);
        status.setPatientId("patient-" + correlationId);
        status.setReports(Arrays.stream(reportIds).map(reportId -> {
            PatientReportingEvaluationStatus.Report report = new PatientReportingEvaluationStatus.Report();
            report.setReportTrackingId(reportId);
            report.setReportType("ACH");
            return report;
        }).toList());
        database.template.insert(status);
        for (int i = 0; i < resourceCount; i++) {
            database.template.insert(resource(facilityId, correlationId));
        }
    }

    private static Resource resource(String facilityId, String correlationId) {
        Resource resource = new Resource();
        resource.setId(UUID.randomUUID().toString());
        resource.setFacilityId(facilityId);
        resource.setCorrelationId(correlationId);
        resource.setResourceType(ResourceType.Observation);
        resource.setResource("{}");
        return resource;
    }

    private static long allResources() {
        return database.template.count(new Query(), Resource.class);
    }

    private static long resources(String facilityId, String correlationId) {
        return database.template.count(
                query(where("facilityId").is(facilityId).and("correlationId").is(correlationId)), Resource.class);
    }

    private static PatientReportingEvaluationStatus status(String correlationId) {
        return database.template.findOne(
                query(where("correlationId").is(correlationId)), PatientReportingEvaluationStatus.class);
    }
}
