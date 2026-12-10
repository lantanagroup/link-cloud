package com.lantanagroup.link.measureeval.services;

import com.lantanagroup.link.measureeval.configs.RetentionSettings;
import com.lantanagroup.link.measureeval.entities.PatientReportingEvaluationStatus;
import com.lantanagroup.link.measureeval.entities.Resource;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import org.bson.Document;
import org.junit.jupiter.api.Test;
import org.junit.jupiter.api.condition.EnabledIfSystemProperty;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.testcontainers.containers.GenericContainer;

import java.time.Duration;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicInteger;

import static org.junit.jupiter.api.Assertions.assertEquals;

/**
 * Times the largest retention cleanup: 25 reports, Report's default cap. Run by hand, never in a normal build:
 *
 * <pre>mvn -pl measureeval -am test -Dtest=ReportClinicalDataDeletionPerfTest -Dsurefire.failIfNoSpecifiedTests=false -Dretention.perf=true</pre>
 *
 * <p>Set {@code retention.perf.correlations} and {@code retention.perf.resources} to the sizes seen in a real
 * environment. {@code retention.perf.uri} runs it against another database, such as a Cosmos DB development account,
 * because a local MongoDB says nothing about request units. It creates and drops its own database,
 * {@value MongoTestDatabase#NAME}, and touches no other.
 */
@EnabledIfSystemProperty(named = "retention.perf", matches = "true")
class ReportClinicalDataDeletionPerfTest {
    private static final Logger logger = LoggerFactory.getLogger(ReportClinicalDataDeletionPerfTest.class);

    private static final String FACILITY = "Hospital1";
    private static final int INSERT_BATCH = 1000;

    private final int reports = Integer.getInteger("retention.perf.reports", 25);
    private final int correlations = Integer.getInteger("retention.perf.correlations", 100);
    private final int resources = Integer.getInteger("retention.perf.resources", 200);
    private final int resourceBytes = Integer.getInteger("retention.perf.resource-bytes", 1500);
    private final int batchSize = Integer.getInteger("retention.perf.batch-size", 500);

    @Test
    void largestCleanup() throws Exception {
        String uri = System.getProperty("retention.perf.uri");
        if (uri != null) {
            measure(new MongoTestDatabase(uri));
            return;
        }
        try (GenericContainer<?> mongo = MongoTestDatabase.container()) {
            mongo.start();
            measure(new MongoTestDatabase(mongo));
        }
    }

    private void measure(MongoTestDatabase database) throws Exception {
        // Drops the database even on a failure, because an external one would keep it. Runs before the client closes.
        try (database; AutoCloseable drop = database::drop) {
            database.drop();
            new IndexCreator(database.template).contextRefreshed();
            List<String> reportIds = seed(database);

            AtomicInteger throttled = new AtomicInteger();
            RetentionSettings settings = new RetentionSettings(batchSize, 100, 10, Duration.ofSeconds(30));
            CosmosThrottle throttle = new CosmosThrottle(settings, millis -> {
                throttled.incrementAndGet();
                Thread.sleep(millis);
            });
            ReportClinicalDataDeletionService service =
                    new ReportClinicalDataDeletionService(database.template, throttle, settings);

            long started = System.nanoTime();
            long deleted = 0;
            for (String reportId : reportIds) {
                deleted += service.deleteReportData(FACILITY, reportId, RetentionMode.SCRUB);
            }
            Duration elapsed = Duration.ofNanos(System.nanoTime() - started);

            logger.info("Deleted {} resources of {} reports in {} (batch size {}, throttled {} times)",
                    deleted, reports, elapsed, batchSize, throttled);
            assertEquals((long) reports * correlations * resources, deleted);
        }
    }

    private List<String> seed(MongoTestDatabase database) {
        String body = "x".repeat(resourceBytes);
        List<String> reportIds = new ArrayList<>();
        List<Document> batch = new ArrayList<>();
        for (int r = 0; r < reports; r++) {
            String reportId = UUID.randomUUID().toString();
            reportIds.add(reportId);
            for (int c = 0; c < correlations; c++) {
                String correlationId = UUID.randomUUID().toString();
                PatientReportingEvaluationStatus.Report entry = new PatientReportingEvaluationStatus.Report();
                entry.setReportTrackingId(reportId);
                PatientReportingEvaluationStatus status = new PatientReportingEvaluationStatus();
                status.setFacilityId(FACILITY);
                status.setCorrelationId(correlationId);
                status.setReports(List.of(entry));
                database.template.insert(status);
                for (int i = 0; i < resources; i++) {
                    batch.add(new Document("_id", UUID.randomUUID().toString())
                            .append("facilityId", FACILITY)
                            .append("correlationId", correlationId)
                            .append("resource", body));
                    if (batch.size() == INSERT_BATCH) {
                        insert(database, batch);
                    }
                }
            }
        }
        if (!batch.isEmpty()) {
            insert(database, batch);
        }
        return reportIds;
    }

    private static void insert(MongoTestDatabase database, List<Document> batch) {
        database.template.insert(batch, database.template.getCollectionName(Resource.class));
        batch.clear();
    }
}
