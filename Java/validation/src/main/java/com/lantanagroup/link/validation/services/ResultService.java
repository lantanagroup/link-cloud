package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.utils.IssueSeverityUtils;
import com.lantanagroup.link.validation.entities.Result;
import com.lantanagroup.link.validation.models.CategoryIssueModel;
import com.lantanagroup.link.validation.models.CategoryIssuePage;
import org.springframework.data.domain.PageRequest;
import org.springframework.data.domain.Sort;
import com.lantanagroup.link.validation.models.CategorySummaryModel;
import com.lantanagroup.link.validation.models.ResultSummaryModel;
import com.lantanagroup.link.validation.repositories.ResultRepository;
import org.hl7.fhir.r4.model.OperationOutcome;
import org.springframework.stereotype.Service;
import org.springframework.transaction.annotation.Transactional;

import java.util.List;
import java.util.Set;

@Service
public class ResultService {
    private final ResultRepository resultRepository;

    public ResultService(ResultRepository resultRepository) {
        this.resultRepository = resultRepository;
    }

    private static final String UNCATEGORIZED_CATEGORY_ID = "uncategorized";

    /**
     * The severities a rubric finding is counted with ({@link ReportedRubricFindings#isReported}), so a check's
     * drill-down and live count list what its stored count counted.
     */
    private static final Set<OperationOutcome.IssueSeverity> REPORTED_CHECK_SEVERITIES =
            Set.of(OperationOutcome.IssueSeverity.ERROR, OperationOutcome.IssueSeverity.WARNING);

    /**
     * A page of a report's saved findings under one stored count: a legacy category, {@code uncategorized}, or a
     * rubric check id, whose findings are found by the check id they were saved with.
     */
    @Transactional(readOnly = true)
    public CategoryIssuePage getCategoryIssuesPage(
            String facilityId, String reportId, String categoryId, int pageNumber, int pageSize) {
        var pageable = PageRequest.of(pageNumber - 1, pageSize,
                Sort.by("id"));
        boolean uncategorized = UNCATEGORIZED_CATEGORY_ID.equalsIgnoreCase(categoryId);
        long checkCount = uncategorized
                ? 0
                : resultRepository.countByFacilityIdAndReportIdAndCheckIdAndSeverityIn(
                        facilityId, reportId, categoryId, REPORTED_CHECK_SEVERITIES);
        List<Result> page;
        long totalCount;
        if (checkCount > 0) {
            page = resultRepository.findAllByFacilityIdAndReportIdAndCheckIdAndSeverityIn(
                    facilityId, reportId, categoryId, REPORTED_CHECK_SEVERITIES, pageable);
            totalCount = checkCount;
        } else {
            page = uncategorized
                    ? resultRepository.findUncategorizedResults(facilityId, reportId, pageable)
                    : resultRepository.findCategoryResults(facilityId, reportId, categoryId, pageable);
            totalCount = resultRepository.countSavedCategoryResults(facilityId, reportId, categoryId);
        }
        var records = page.stream().map(result -> new CategoryIssueModel(
                result.getLocation(), result.getMessage(), result.getCode().toString(),
                result.getExpression(), result.getPatientId(), result.getProfile())).toList();
        return new CategoryIssuePage(records,
                new CategoryIssuePage.Metadata(
                        pageSize, pageNumber, totalCount, (int) Math.ceil((double) totalCount / pageSize)));
    }

    /**
     * Replaces a patient's saved results for a report with {@code results}, in one transaction, so validating the
     * patient again leaves one set of results rather than adding a second. An empty list removes them.
     */
    @Transactional
    public void replacePatientResults(String facilityId, String reportId, String patientId, List<Result> results) {
        // Category links first: result_category references result.
        resultRepository.deletePatientResultCategories(facilityId, reportId, patientId);
        resultRepository.deletePatientResults(facilityId, reportId, patientId);
        resultRepository.saveAll(results);
    }

    /**
     * Gets results for a facility and report; optionally filters by a minimum severity
     *
     * @param facilityId The facility ID
     * @param reportId   The report ID
     * @param severity   The minimum severity threshold
     * @return List of filtered Result objects
     */
    public List<Result> getReportResults(String facilityId, String reportId, OperationOutcome.IssueSeverity severity) {
        return resultRepository.findAllByFacilityIdAndReportId(facilityId, reportId).stream()
                .filter(result -> IssueSeverityUtils.isAsSevere(result.getSeverity(), severity))
                .toList();
    }

    /**
     * Counts results at or above {@code severity} without loading result rows or their messages.
     */
    public ResultSummaryModel summarizeReportResults(String facilityId, String reportId, OperationOutcome.IssueSeverity severity) {
        long count = resultRepository.countByFacilityIdAndReportIdAndSeverityIn(
                facilityId,
                reportId,
                IssueSeverityUtils.atLeastAsSevere(severity));
        return new ResultSummaryModel(count, severity.name());
    }

    /**
     * Gets results for a facility, report, and patient; optionally filters by a minimum severity
     *
     * @param facilityId The facility ID
     * @param reportId   The report ID
     * @param patientId  The patient ID
     * @param severity   The minimum severity threshold
     * @return List of filtered Result objects
     */
    public List<Result> getReportPatientResults(String facilityId, String reportId, String patientId, 
                                               OperationOutcome.IssueSeverity severity) {
        return resultRepository.findAllByFacilityIdAndReportIdAndPatientId(facilityId, reportId, patientId).stream()
                .filter(result -> IssueSeverityUtils.isAsSevere(result.getSeverity(), severity))
                .toList();
    }

    /**
     * Gets categories that have issues associated with them for a facility and report
     *
     * @param facilityId The facility ID
     * @param reportId   The report ID
     * @return List of CategorySummaryDTO objects
     */
    @Transactional(readOnly = true)
    public List<CategorySummaryModel> getReportCategories(String facilityId, String reportId) {
        List<Result> allResults = resultRepository.findAllByFacilityIdAndReportId(facilityId, reportId);
        // A reported rubric finding counts under its check, as its stored count does, and nowhere else.
        List<CategorySummaryModel> checks = allResults.stream()
                .filter(ResultService::isReportedCheckResult)
                .collect(java.util.stream.Collectors.groupingBy(Result::getCheckId))
                .entrySet()
                .stream()
                .map(entry -> new CategorySummaryModel(
                        entry.getKey(),
                        entry.getValue().size(),
                        entry.getValue().stream()
                                .noneMatch(r -> r.getSeverity() == OperationOutcome.IssueSeverity.ERROR)))
                .toList();
        List<Result> results = allResults.stream()
                .filter(result -> !isReportedCheckResult(result))
                .toList();

        // Count results without categories for the Uncategorized group
        long uncategorizedCount = results.stream()
                .filter(result -> result.getCategories() == null || result.getCategories().isEmpty())
                .count();

        // Group results by category and count issues
        var categories = results.stream()
                .filter(result -> result.getCategories() != null && !result.getCategories().isEmpty())
                .flatMap(result -> result.getCategories()
                        .stream()
                        .map(category -> new CategorySummaryModel(category.getId(), 1, category.isAcceptable())));

        var groupedCategories = categories
                .collect(java.util.stream.Collectors.groupingBy(
                        CategorySummaryModel::getCategoryId,
                        java.util.stream.Collectors.reducing(
                                null,
                                (a, b) -> new CategorySummaryModel(b.getCategoryId(), (a != null ? a.getIssues() : 0) + b.getIssues(), (a != null && a.isAcceptable()) || b.isAcceptable())
                        )
                ));

        // Add the Uncategorized category if there are any uncategorized results
        if (uncategorizedCount > 0) {
            groupedCategories.put(UNCATEGORIZED_CATEGORY_ID,
                    new CategorySummaryModel(UNCATEGORIZED_CATEGORY_ID, (int) uncategorizedCount, false));
        }

        return java.util.stream.Stream.concat(groupedCategories.values().stream(), checks.stream())
                .toList();
    }

    /**
     * Gets issues associated with a specific category for a facility and report
     *
     * @param facilityId The facility ID
     * @param reportId   The report ID
     * @param categoryId The category ID
     * @return List of CategoryIssueDTO objects
     */
    public List<CategoryIssueModel> getCategoryIssues(String facilityId, String reportId, String categoryId) {
        List<Result> results = resultRepository.findAllByFacilityIdAndReportId(facilityId, reportId);

        // Handle the special case for Uncategorized category
        if (categoryId.equalsIgnoreCase(UNCATEGORIZED_CATEGORY_ID)) {
            return results.stream()
                    .filter(result -> result.getCategories() == null || result.getCategories().isEmpty())
                    .map(result -> new CategoryIssueModel(
                            result.getLocation(),
                            result.getMessage(),
                            result.getCode().toString(),
                            result.getExpression(),
                            result.getPatientId(),
                            result.getProfile()))
                    .toList();
        }

        // Handle regular categories
        return results.stream()
                .filter(result -> result.getCategories() != null && 
                        result.getCategories().stream().anyMatch(category -> category.getId().equals(categoryId)))
                .map(result -> new CategoryIssueModel(
                        result.getLocation(),
                        result.getMessage(),
                        result.getCode().toString(),
                        result.getExpression(),
                        result.getPatientId(),
                        result.getProfile()))
                .toList();
    }

    private static boolean isReportedCheckResult(Result result) {
        return result.getCheckId() != null && REPORTED_CHECK_SEVERITIES.contains(result.getSeverity());
    }
}
