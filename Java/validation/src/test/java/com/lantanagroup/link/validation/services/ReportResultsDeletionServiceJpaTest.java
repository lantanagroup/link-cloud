package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.CategorySeverity;
import com.lantanagroup.link.validation.entities.LegacyShadowFinding;
import com.lantanagroup.link.validation.entities.LegacyShadowResult;
import com.lantanagroup.link.validation.entities.PatientCategoryCount;
import com.lantanagroup.link.validation.entities.ReportCategoryCount;
import com.lantanagroup.link.validation.entities.ReportCategoryCountStatus;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.entities.Rubric;
import com.lantanagroup.link.validation.entities.RubricCheck;
import com.lantanagroup.link.validation.entities.RubricFinding;
import com.lantanagroup.link.validation.entities.RubricResult;
import com.lantanagroup.link.validation.entities.RubricVersion;
import com.lantanagroup.link.validation.entities.ShadowComparisonResult;
import com.lantanagroup.link.validation.enums.CheckType;
import com.lantanagroup.link.validation.enums.PiqiDimension;
import com.lantanagroup.link.validation.enums.RubricResultStatus;
import com.lantanagroup.link.validation.enums.RubricVersionStatus;
import com.lantanagroup.link.validation.enums.Severity;
import com.lantanagroup.link.validation.exceptions.ReportResultsDeletionException;
import com.lantanagroup.link.validation.repositories.CategoryRepository;
import com.lantanagroup.link.validation.repositories.LegacyShadowFindingRepository;
import com.lantanagroup.link.validation.repositories.LegacyShadowResultRepository;
import com.lantanagroup.link.validation.repositories.PatientCategoryCountRepository;
import com.lantanagroup.link.validation.repositories.ReportCategoryCountRepository;
import com.lantanagroup.link.validation.repositories.ReportCategoryCountStatusRepository;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import com.lantanagroup.link.validation.repositories.RubricCheckRepository;
import com.lantanagroup.link.validation.repositories.RubricFindingRepository;
import com.lantanagroup.link.validation.repositories.RubricRepository;
import com.lantanagroup.link.validation.repositories.RubricResultRepository;
import com.lantanagroup.link.validation.repositories.RubricVersionRepository;
import com.lantanagroup.link.validation.repositories.ShadowComparisonResultRepository;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.junit.jupiter.api.AfterEach;
import org.junit.jupiter.api.BeforeEach;
import org.junit.jupiter.api.Test;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.boot.test.autoconfigure.jdbc.AutoConfigureTestDatabase;
import org.springframework.boot.test.autoconfigure.orm.jpa.DataJpaTest;
import org.springframework.boot.test.context.TestConfiguration;
import org.springframework.context.annotation.Bean;
import org.springframework.context.annotation.Import;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.annotation.Propagation;
import org.springframework.transaction.annotation.Transactional;

import java.time.OffsetDateTime;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.CancellationException;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;

/**
 * Runs with real transactions (the test itself is not transactional), so each batch commits as it does in the
 * service, and a batch that fails can be seen to leave the earlier ones deleted. Hibernate creates the schema with
 * its foreign keys, so deleting a parent before its children fails here as it would on SQL Server.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:reportresultsdeletion;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Transactional(propagation = Propagation.NOT_SUPPORTED)
@Import(ReportResultsDeletionService.class)
class ReportResultsDeletionServiceJpaTest {
    private static final String FACILITY_ID = "facility";
    private static final String REPORT_ID = "report-1";
    private static final String RUBRIC_ID = "rubric";

    /** How to count each table's rows for one facility and report. */
    private static final Map<String, String> ROW_COUNTS = rowCounts();

    @TestConfiguration
    static class Config {
        @Bean
        ObjectMapper objectMapper() {
            return new ObjectMapper();
        }
    }

    @Autowired
    private ReportResultsDeletionService service;
    @Autowired
    private JdbcTemplate jdbcTemplate;
    @Autowired
    private PlatformTransactionManager transactionManager;
    @Autowired
    private CategoryRepository categoryRepository;
    @Autowired
    private ResultRepository resultRepository;
    @Autowired
    private PatientCategoryCountRepository patientCategoryCountRepository;
    @Autowired
    private ReportCategoryCountRepository reportCategoryCountRepository;
    @Autowired
    private ReportCategoryCountStatusRepository reportCategoryCountStatusRepository;
    @Autowired
    private RubricRepository rubricRepository;
    @Autowired
    private RubricVersionRepository rubricVersionRepository;
    @Autowired
    private RubricCheckRepository rubricCheckRepository;
    @Autowired
    private RubricResultRepository rubricResultRepository;
    @Autowired
    private RubricFindingRepository rubricFindingRepository;
    @Autowired
    private LegacyShadowResultRepository legacyShadowResultRepository;
    @Autowired
    private LegacyShadowFindingRepository legacyShadowFindingRepository;
    @Autowired
    private ShadowComparisonResultRepository shadowComparisonResultRepository;

    private Category category;
    private RubricVersion rubricVersion;
    private RubricCheck rubricCheck;

    @BeforeEach
    void setUp() {
        category = new Category();
        category.setId("category-a");
        category.setTitle("Category A");
        category.setSeverity(CategorySeverity.WARNING);
        category.setGuidance("Fix it.");
        category = categoryRepository.save(category);

        rubricRepository.save(Rubric.builder().rubricId(RUBRIC_ID).title(RUBRIC_ID).owner("qa").build());
        rubricVersion = rubricVersionRepository.save(RubricVersion.builder()
                .rubricId(RUBRIC_ID).semver("1.0.0").status(RubricVersionStatus.PUBLISHED).checksum("checksum")
                .build());
        rubricCheck = rubricCheckRepository.save(RubricCheck.builder()
                .rubricVersionId(rubricVersion.getRubricVersionId())
                .checkLocalId("check")
                .type(CheckType.CUSTOM)
                .dimension(PiqiDimension.CONFORMANCE)
                .ordinal(1)
                .enabled(true)
                .deleted(false)
                .build());
    }

    @AfterEach
    void cleanUp() {
        jdbcTemplate.execute("DROP TABLE IF EXISTS retention_blocker");
        for (String table : List.of(
                "result_category", "result", "patient_category_count", "report_category_count",
                "report_category_count_status", "rubric_finding", "rubric_result", "legacy_shadow_finding",
                "legacy_shadow_result", "shadow_comparison_result", "rubric_check", "rubric_version", "rubric",
                "category")) {
            jdbcTemplate.execute("DELETE FROM " + table);
        }
    }

    @Test
    void scrub_deletesTheReportsFindings_andKeepsItsStoredCounts() {
        seedReport(FACILITY_ID, REPORT_ID, 2);

        long deleted = service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB);

        assertEquals(rows(0, 1), rows(FACILITY_ID, REPORT_ID));
        // 2 results and their 2 category links, 1 patient count, 1 rubric result with 2 findings, 1 legacy result
        // with 2 findings, and 1 comparison.
        assertEquals(12, deleted);
    }

    @Test
    void purge_alsoDeletesTheStoredCounts() {
        seedReport(FACILITY_ID, REPORT_ID, 2);

        long deleted = service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.PURGE);

        assertEquals(rows(0, 0), rows(FACILITY_ID, REPORT_ID));
        assertEquals(14, deleted);
    }

    @Test
    void purge_leavesOtherReportsAndFacilitiesAlone() {
        seedReport(FACILITY_ID, REPORT_ID, 2);
        seedReport(FACILITY_ID, "report-2", 2);
        seedReport("other-facility", REPORT_ID, 2);
        // A rubric request made without a subject belongs to no report.
        rubricResult(null, null, 2);

        service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.PURGE);

        assertEquals(rows(2, 1), rows(FACILITY_ID, "report-2"));
        // Every table but the rubric ones is matched on the facility as well. A real report id belongs to one
        // facility, so the rubric rows going here is the cost of matching them on the report id alone.
        Map<String, Integer> sameReportIdElsewhere = rows(2, 1);
        sameReportIdElsewhere.put("rubric_finding", 0);
        sameReportIdElsewhere.put("rubric_result", 0);
        assertEquals(sameReportIdElsewhere, rows("other-facility", REPORT_ID));
        assertEquals(1, count("SELECT COUNT(*) FROM rubric_result WHERE report_id IS NULL"));
        assertEquals(2, count("SELECT COUNT(*) FROM rubric_finding f JOIN rubric_result r"
                + " ON r.result_id = f.result_id WHERE r.report_id IS NULL"));
    }

    @Test
    void rubricResultSavedWithoutAFacility_isDeletedWithItsReport() {
        // The REST endpoint can save a result with a report id and no facility id.
        rubricResult(null, REPORT_ID, 2);
        rubricResult(null, "report-2", 2);

        long deleted = service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB);

        assertEquals(3, deleted);
        assertEquals(0, count("SELECT COUNT(*) FROM rubric_result WHERE report_id = ?", REPORT_ID));
        assertEquals(1, count("SELECT COUNT(*) FROM rubric_result WHERE report_id = ?", "report-2"));
        assertEquals(2, count("SELECT COUNT(*) FROM rubric_finding"));
    }

    @Test
    void calledAgain_deletesNothing() {
        seedReport(FACILITY_ID, REPORT_ID, 2);
        service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB);

        long deleted = service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB);

        assertEquals(0, deleted);
    }

    @Test
    void reportWithNoRows_deletesNothing() {
        assertEquals(0, service.deleteReportResults(FACILITY_ID, "never-validated", RetentionMode.PURGE));
    }

    @Test
    void moreRowsThanOneBatch_areAllDeleted() {
        seedReport(FACILITY_ID, REPORT_ID, 5);
        var smallBatches = new ReportResultsDeletionService(jdbcTemplate, transactionManager, 2);

        long deleted = smallBatches.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.PURGE);

        assertEquals(rows(0, 0), rows(FACILITY_ID, REPORT_ID));
        // 5 results and their 5 category links, 5 rubric findings, 5 legacy findings, and 1 row in each of the
        // other six tables.
        assertEquals(26, deleted);
    }

    @Test
    void whenABatchFails_reportsWhatWasDeleted_andASecondRunDeletesTheRest() {
        seedReport(FACILITY_ID, REPORT_ID, 2);
        // Something still pointing at the report's rubric result, so deleting that row fails.
        jdbcTemplate.execute("CREATE TABLE retention_blocker (result_id BIGINT NOT NULL,"
                + " FOREIGN KEY (result_id) REFERENCES rubric_result (result_id))");
        jdbcTemplate.update("INSERT INTO retention_blocker SELECT result_id FROM rubric_result");

        ReportResultsDeletionException failure = assertThrows(ReportResultsDeletionException.class,
                () -> service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB));

        // The 2 results, their 2 category links, the patient count and the 2 rubric findings were committed
        // before the rubric result failed.
        assertEquals(7, failure.getRecordsDeleted());
        Map<String, Integer> remaining = rows(FACILITY_ID, REPORT_ID);
        assertEquals(0, remaining.get("result"));
        assertEquals(0, remaining.get("rubric_finding"));
        assertEquals(1, remaining.get("rubric_result"));
        assertEquals(1, remaining.get("legacy_shadow_result"));

        jdbcTemplate.execute("DROP TABLE retention_blocker");
        long deleted = service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB);

        assertEquals(rows(0, 1), rows(FACILITY_ID, REPORT_ID));
        assertEquals(5, deleted);
    }

    @Test
    void whenDeletingResultsFails_theirCategoryLinksAreKept() {
        seedReport(FACILITY_ID, REPORT_ID, 2);
        // Something still pointing at the report's results, so the second statement of the batch fails.
        jdbcTemplate.execute("CREATE TABLE retention_blocker (result_id BIGINT NOT NULL,"
                + " FOREIGN KEY (result_id) REFERENCES result (id))");
        jdbcTemplate.update("INSERT INTO retention_blocker SELECT id FROM result");

        ReportResultsDeletionException failure = assertThrows(ReportResultsDeletionException.class,
                () -> service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB));

        // The links were deleted in the same transaction as the results, so they came back with them.
        assertEquals(0, failure.getRecordsDeleted());
        assertEquals(rows(2, 1), rows(FACILITY_ID, REPORT_ID));
    }

    @Test
    void interruptedThread_stopsWithoutReportingAFailure() {
        seedReport(FACILITY_ID, REPORT_ID, 2);
        Thread.currentThread().interrupt();
        try {
            assertThrows(CancellationException.class,
                    () -> service.deleteReportResults(FACILITY_ID, REPORT_ID, RetentionMode.SCRUB));
        } finally {
            // Clear the flag so it does not leak into the next test.
            Thread.interrupted();
        }

        assertEquals(rows(2, 1), rows(FACILITY_ID, REPORT_ID));
    }

    @Test
    void missingArguments_areRejected() {
        assertThrows(IllegalArgumentException.class,
                () -> service.deleteReportResults(" ", REPORT_ID, RetentionMode.SCRUB));
        assertThrows(IllegalArgumentException.class,
                () -> service.deleteReportResults(FACILITY_ID, null, RetentionMode.SCRUB));
        assertThrows(IllegalArgumentException.class,
                () -> service.deleteReportResults(FACILITY_ID, REPORT_ID, null));
    }

    /**
     * Stores one patient's worth of every kind of row for the report: {@code findings} results with a category
     * each, a patient count, a rubric result and a legacy result with {@code findings} findings each, a comparison,
     * and the report's stored count and status.
     */
    private void seedReport(String facilityId, String reportId, int findings) {
        for (int i = 0; i < findings; i++) {
            Result result = new Result();
            result.setFacilityId(facilityId);
            result.setReportId(reportId);
            result.setPatientId("patient");
            result.setSeverity(OperationOutcome.IssueSeverity.ERROR);
            result.setCode(OperationOutcome.IssueType.INVALID);
            result.setMessage("finding " + i);
            result.setCategories(List.of(category));
            resultRepository.save(result);
        }

        PatientCategoryCount patientCount = new PatientCategoryCount();
        patientCount.setFacilityId(facilityId);
        patientCount.setReportId(reportId);
        patientCount.setPatientId("patient");
        patientCount.setCategoryId(category.getId());
        patientCount.setIssues(findings);
        patientCategoryCountRepository.save(patientCount);

        ReportCategoryCount reportCount = new ReportCategoryCount();
        reportCount.setFacilityId(facilityId);
        reportCount.setReportId(reportId);
        reportCount.setCategoryId(category.getId());
        reportCount.setTitle(category.getTitle());
        reportCount.setIssues(findings);
        reportCategoryCountRepository.save(reportCount);

        ReportCategoryCountStatus status = new ReportCategoryCountStatus();
        status.setFacilityId(facilityId);
        status.setReportId(reportId);
        status.setLastUpdated(OffsetDateTime.now());
        reportCategoryCountStatusRepository.save(status);

        rubricResult(facilityId, reportId, findings);

        LegacyShadowResult legacyResult = legacyShadowResultRepository.save(LegacyShadowResult.builder()
                .facilityId(facilityId).patientId("patient").reportId(reportId)
                .requestedAt(OffsetDateTime.now()).completedAt(OffsetDateTime.now()).durationMs(5)
                .build());
        for (int i = 0; i < findings; i++) {
            legacyShadowFindingRepository.save(LegacyShadowFinding.builder()
                    .resultId(legacyResult.getResultId())
                    .severity(OperationOutcome.IssueSeverity.WARNING)
                    .code(OperationOutcome.IssueType.INVALID)
                    .message("finding " + i)
                    .build());
        }

        shadowComparisonResultRepository.save(ShadowComparisonResult.builder()
                .facilityId(facilityId).patientId("patient").reportId(reportId)
                .ranNewEngine(true).matched(true).comparedAt(OffsetDateTime.now())
                .build());
    }

    private void rubricResult(String facilityId, String reportId, int findings) {
        RubricResult result = rubricResultRepository.save(RubricResult.builder()
                .requestId(UUID.randomUUID())
                .rubricId(RUBRIC_ID)
                .rubricVersionId(rubricVersion.getRubricVersionId())
                .status(RubricResultStatus.UNACCEPTABLE)
                .facilityId(facilityId)
                .reportId(reportId)
                .requestedAt(OffsetDateTime.now())
                .completedAt(OffsetDateTime.now())
                .durationMs(5)
                .build());
        for (int i = 0; i < findings; i++) {
            rubricFindingRepository.save(RubricFinding.builder()
                    .resultId(result.getResultId())
                    .checkId(rubricCheck.getCheckId())
                    .dimension(PiqiDimension.CONFORMANCE)
                    .severity(Severity.ERROR)
                    .code("x")
                    .message("finding " + i)
                    .build());
        }
    }

    /** The rows a report seeded with {@code findings} findings has, with or without its stored counts. */
    private static Map<String, Integer> rows(int findings, int storedCounts) {
        int parents = findings > 0 ? 1 : 0;
        Map<String, Integer> rows = new LinkedHashMap<>();
        rows.put("result", findings);
        rows.put("result_category", findings);
        rows.put("patient_category_count", parents);
        rows.put("rubric_finding", findings);
        rows.put("rubric_result", parents);
        rows.put("legacy_shadow_finding", findings);
        rows.put("legacy_shadow_result", parents);
        rows.put("shadow_comparison_result", parents);
        rows.put("report_category_count", storedCounts);
        rows.put("report_category_count_status", storedCounts);
        return rows;
    }

    private Map<String, Integer> rows(String facilityId, String reportId) {
        Map<String, Integer> rows = new LinkedHashMap<>();
        ROW_COUNTS.forEach((table, sql) -> rows.put(table, count(sql, facilityId, reportId)));
        return rows;
    }

    private int count(String sql, Object... args) {
        Integer rows = jdbcTemplate.queryForObject(sql, Integer.class, args);
        return rows == null ? 0 : rows;
    }

    private static Map<String, String> rowCounts() {
        Map<String, String> sql = new LinkedHashMap<>();
        sql.put("result", ownRows("result"));
        sql.put("result_category", childRows("result_category", "result_id", "result", "id"));
        sql.put("patient_category_count", ownRows("patient_category_count"));
        sql.put("rubric_finding", childRows("rubric_finding", "result_id", "rubric_result", "result_id"));
        sql.put("rubric_result", ownRows("rubric_result"));
        sql.put("legacy_shadow_finding",
                childRows("legacy_shadow_finding", "result_id", "legacy_shadow_result", "result_id"));
        sql.put("legacy_shadow_result", ownRows("legacy_shadow_result"));
        sql.put("shadow_comparison_result", ownRows("shadow_comparison_result"));
        sql.put("report_category_count", ownRows("report_category_count"));
        sql.put("report_category_count_status", ownRows("report_category_count_status"));
        return sql;
    }

    private static String ownRows(String table) {
        return "SELECT COUNT(*) FROM " + table + " WHERE facility_id = ? AND report_id = ?";
    }

    private static String childRows(String child, String childKey, String parent, String parentKey) {
        return "SELECT COUNT(*) FROM " + child + " c JOIN " + parent + " p ON p." + parentKey + " = c." + childKey
                + " WHERE p.facility_id = ? AND p.report_id = ?";
    }
}
