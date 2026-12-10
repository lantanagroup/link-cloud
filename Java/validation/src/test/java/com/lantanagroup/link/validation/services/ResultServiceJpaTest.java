package com.lantanagroup.link.validation.services;

import com.fasterxml.jackson.databind.ObjectMapper;
import com.lantanagroup.link.validation.entities.Category;
import com.lantanagroup.link.validation.entities.CategorySeverity;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.models.CategoryIssueModel;
import com.lantanagroup.link.validation.models.CategoryIssuePage;
import com.lantanagroup.link.validation.models.CategorySummaryModel;
import com.lantanagroup.link.validation.repositories.CategoryRepository;
import com.lantanagroup.link.validation.repositories.ResultRepository;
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
import org.springframework.transaction.annotation.Propagation;
import org.springframework.transaction.annotation.Transactional;

import java.util.List;
import java.util.Map;
import java.util.stream.Collectors;

import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertThrows;
import static org.junit.jupiter.api.Assertions.assertTrue;

/**
 * Runs with real transactions (the test itself is not transactional), so a failed save can be seen to roll back the
 * delete that came before it.
 */
@DataJpaTest(properties = {
        "spring.datasource.url=jdbc:h2:mem:resultservice;MODE=MSSQLServer;DB_CLOSE_DELAY=-1",
        "spring.datasource.driver-class-name=org.h2.Driver",
        "spring.jpa.hibernate.ddl-auto=create-drop"
})
@AutoConfigureTestDatabase(replace = AutoConfigureTestDatabase.Replace.NONE)
@Transactional(propagation = Propagation.NOT_SUPPORTED)
@Import(ResultService.class)
class ResultServiceJpaTest {
    private static final String FACILITY_ID = "facility";
    private static final String REPORT_ID = "report-1";

    @TestConfiguration
    static class Config {
        @Bean
        ObjectMapper objectMapper() {
            return new ObjectMapper();
        }
    }

    @Autowired
    private ResultService resultService;

    @Autowired
    private ResultRepository resultRepository;

    @Autowired
    private CategoryRepository categoryRepository;

    @Autowired
    private JdbcTemplate jdbcTemplate;

    private Category category;

    @BeforeEach
    void setUp() {
        category = new Category();
        category.setId("category-a");
        category.setTitle("Category A");
        category.setSeverity(CategorySeverity.WARNING);
        category.setGuidance("Fix it.");
        category = categoryRepository.save(category);
    }

    @AfterEach
    void cleanUp() {
        jdbcTemplate.execute("DELETE FROM result_category");
        resultRepository.deleteAll();
        categoryRepository.deleteAll();
    }

    @Test
    void replacePatientResults_calledAgain_leavesOnlyTheNewResults() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1",
                List.of(result("patient-1", "first"), result("patient-1", "second")));

        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(result("patient-1", "third")));

        assertEquals(List.of("third"), messages(REPORT_ID, "patient-1"));
        assertEquals(1, categoryLinks());
    }

    @Test
    void replacePatientResults_leavesOtherPatientsAndReportsAlone() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-2", List.of(result("patient-2", "other")));
        resultService.replacePatientResults(FACILITY_ID, "report-2", "patient-1",
                List.of(result("report-2", "patient-1", "other report")));
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(result("patient-1", "first")));

        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(result("patient-1", "second")));

        assertEquals(List.of("other"), messages(REPORT_ID, "patient-2"));
        assertEquals(List.of("other report"), messages("report-2", "patient-1"));
        assertEquals(List.of("second"), messages(REPORT_ID, "patient-1"));
    }

    @Test
    void replacePatientResults_emptyList_removesThePatientsResults() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(result("patient-1", "first")));

        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of());

        assertEquals(List.of(), messages(REPORT_ID, "patient-1"));
        assertEquals(0, categoryLinks());
    }

    @Test
    void replacePatientResults_whenSavingFails_keepsTheEarlierResults() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(result("patient-1", "first")));
        Result invalid = result("patient-1", "invalid");
        invalid.setMessage(null);

        assertThrows(RuntimeException.class, () -> resultService.replacePatientResults(
                FACILITY_ID, REPORT_ID, "patient-1", List.of(invalid)));

        assertEquals(List.of("first"), messages(REPORT_ID, "patient-1"));
        assertEquals(1, categoryLinks());
    }

    // -------------------------------------------------------------------------
    // Rubric findings: found and counted by the check id they were saved with
    // -------------------------------------------------------------------------

    private static final String CHECK_ID = "diagnosticreport-category-required";

    private Result checkResult(String patientId, String message, OperationOutcome.IssueSeverity severity) {
        Result result = result(patientId, message);
        result.setCategories(List.of());
        result.setSeverity(severity);
        result.setCheckId(CHECK_ID);
        return result;
    }

    /** A rubric finding its check did not report, such as "not evaluated": saved without a check id. */
    private Result unreportedRubricResult(String patientId, String message) {
        Result result = result(patientId, message);
        result.setCategories(List.of());
        result.setSeverity(OperationOutcome.IssueSeverity.INFORMATION);
        return result;
    }

    @Test
    void getCategoryIssuesPage_checkId_listsEveryFindingSavedUnderTheCheck() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(
                checkResult("patient-1", "first", OperationOutcome.IssueSeverity.ERROR),
                unreportedRubricResult("patient-1", "not evaluated")));
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-2", List.of(
                checkResult("patient-2", "second", OperationOutcome.IssueSeverity.ERROR),
                checkResult("patient-2", "lowered by a category", OperationOutcome.IssueSeverity.INFORMATION)));

        CategoryIssuePage page = resultService.getCategoryIssuesPage(FACILITY_ID, REPORT_ID, CHECK_ID, 1, 10);

        assertEquals(List.of("first", "second", "lowered by a category"),
                page.records().stream().map(CategoryIssueModel::getMessage).toList());
        assertEquals(3, page.metadata().totalCount());
    }

    @Test
    void getCategoryIssuesPage_uncategorized_leavesOutFindingsSavedUnderACheck() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(
                checkResult("patient-1", "from a check", OperationOutcome.IssueSeverity.ERROR),
                unreportedRubricResult("patient-1", "not evaluated")));

        CategoryIssuePage page = resultService.getCategoryIssuesPage(FACILITY_ID, REPORT_ID, "uncategorized", 1, 10);

        assertEquals(List.of("not evaluated"), page.records().stream().map(CategoryIssueModel::getMessage).toList());
        assertEquals(1, page.metadata().totalCount());
        assertEquals(1, resultService.getReportCategories(FACILITY_ID, REPORT_ID).stream()
                .filter(summary -> summary.getCategoryId().equals("uncategorized"))
                .findFirst().orElseThrow().getIssues(), "the live summary agrees with the drill-down");
    }

    @Test
    void getCategoryIssuesPage_categoryId_leavesOutACategorizedFindingSavedUnderACheck() {
        Result categorizedCheckFinding = checkResult("patient-1", "from a check", OperationOutcome.IssueSeverity.ERROR);
        categorizedCheckFinding.setCategories(List.of(category));
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(
                result("patient-1", "categorized"),
                categorizedCheckFinding));

        CategoryIssuePage page = resultService.getCategoryIssuesPage(FACILITY_ID, REPORT_ID, "category-a", 1, 10);

        assertEquals(List.of("categorized"), page.records().stream().map(CategoryIssueModel::getMessage).toList());
        assertEquals(1, page.metadata().totalCount());
    }

    @Test
    void getCategoryIssuesPage_categoryId_stillListsTheCategorysFindings() {
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(
                result("patient-1", "categorized"),
                checkResult("patient-1", "from a check", OperationOutcome.IssueSeverity.ERROR)));

        CategoryIssuePage page = resultService.getCategoryIssuesPage(FACILITY_ID, REPORT_ID, "category-a", 1, 10);

        assertEquals(List.of("categorized"), page.records().stream().map(CategoryIssueModel::getMessage).toList());
        assertEquals(1, page.metadata().totalCount());
    }

    @Test
    void getReportCategories_countsReportedCheckFindingsUnderTheirCheckOnly() {
        Result warning = checkResult("patient-1", "warning", OperationOutcome.IssueSeverity.WARNING);
        resultService.replacePatientResults(FACILITY_ID, REPORT_ID, "patient-1", List.of(
                result("patient-1", "categorized"),
                checkResult("patient-1", "error", OperationOutcome.IssueSeverity.ERROR),
                warning,
                unreportedRubricResult("patient-1", "not evaluated")));

        Map<String, CategorySummaryModel> live = resultService.getReportCategories(FACILITY_ID, REPORT_ID).stream()
                .collect(Collectors.toMap(CategorySummaryModel::getCategoryId, summary -> summary));

        assertEquals(1, live.get("category-a").getIssues());
        assertEquals(2, live.get(CHECK_ID).getIssues());
        assertEquals(1, live.get("uncategorized").getIssues(), "the INFORMATION finding has no category");
        assertTrue(!live.get(CHECK_ID).isAcceptable(), "a check with an ERROR finding is unacceptable");
    }

    private Result result(String patientId, String message) {
        return result(REPORT_ID, patientId, message);
    }

    private Result result(String reportId, String patientId, String message) {
        Result result = new Result();
        result.setFacilityId(FACILITY_ID);
        result.setReportId(reportId);
        result.setPatientId(patientId);
        result.setSeverity(OperationOutcome.IssueSeverity.ERROR);
        result.setCode(OperationOutcome.IssueType.INVALID);
        result.setMessage(message);
        result.setCategories(List.of(category));
        return result;
    }

    private List<String> messages(String reportId, String patientId) {
        return resultRepository.findAllByFacilityIdAndReportIdAndPatientId(FACILITY_ID, reportId, patientId)
                .stream()
                .map(Result::getMessage)
                .sorted()
                .toList();
    }

    private int categoryLinks() {
        Integer links = jdbcTemplate.queryForObject("SELECT COUNT(*) FROM result_category", Integer.class);
        return links == null ? 0 : links;
    }
}
