package com.lantanagroup.link.validation.services;

import com.lantanagroup.link.shared.kafka.records.retention.RetentionMode;
import com.lantanagroup.link.shared.kafka.retention.ReportDataDeletionException;
import com.lantanagroup.link.shared.utils.LogUtils;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;
import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.jdbc.core.JdbcTemplate;
import org.springframework.jdbc.core.namedparam.NamedParameterJdbcTemplate;
import org.springframework.stereotype.Service;
import org.springframework.transaction.PlatformTransactionManager;
import org.springframework.transaction.support.TransactionTemplate;
import org.springframework.util.Assert;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CancellationException;

/**
 * Deletes what validation stores for one report, for data retention (LEGLINK-1215).
 *
 * <p>A scrub deletes every row keyed to the report except its stored category counts
 * ({@code report_category_count} and {@code report_category_count_status}), which outlive the findings. A purge
 * deletes those too. Nothing is left pointing at a deleted row: child rows go before their parents, because no
 * foreign key here cascades.
 *
 * <p>Rows are deleted in batches that each commit on their own, sized to keep a large report from taking a table
 * lock that would block validation of other reports. A failure keeps what was already deleted. Running it again
 * removes the rest; a report with nothing left deletes 0 rows.
 *
 * <p>Rows are matched on facility id and report id, which is how every table is indexed, except the rubric results:
 * those are matched on the report id alone.
 *
 * <p>Not deleted: {@code rubric_result} rows that have no report id (requests made without a subject). Nothing in
 * blob storage is deleted either, because validation owns no blob that is kept for a report: the pre-qualification
 * OperationOutcome is added to the patient's NDJSON blob, which Report creates and removes; a shadow-comparison
 * findings blob is deleted by {@code ShadowValidationConsumer} once the comparison has run; and the daily
 * shadow-comparison CSV is one file per day, not per report.
 */
@Service
public class ReportResultsDeletionService {
    private static final Logger logger = LoggerFactory.getLogger(ReportResultsDeletionService.class);

    // SQL Server swaps row locks for a table lock once one statement holds about 5,000 locks on one index. A batch of
    // results also deletes their category links, and measured locally (2.2 links per result) a batch of 2,000 took
    // 4,499 locks per result_category index. 1,000 leaves room for a report with up to 5 links per result.
    static final int DEFAULT_BATCH_SIZE = 1000;

    /**
     * One table's rows for a report, deleted a batch at a time. A statement can use {@code :batchSize},
     * {@code :facilityId} and {@code :reportId}. The statements of one batch run in one transaction, and the last
     * one decides whether another batch is needed.
     */
    private record Step(String table, List<String> statements) {
        Step(String table, String statement) {
            this(table, List.of(statement));
        }
    }

    private static final List<Step> FINDINGS = List.of(
            // result_category has no id of its own, so its rows go with the batch of results they belong to. Both
            // statements pick the same results as long as nothing else writes the report's results between them.
            // If something does, the result delete hits the foreign key and the batch rolls back.
            new Step("result", List.of(
                    "DELETE FROM result_category WHERE result_id IN (SELECT TOP (:batchSize) id FROM result"
                            + " WHERE facility_id = :facilityId AND report_id = :reportId ORDER BY id)",
                    "DELETE FROM result WHERE id IN (SELECT TOP (:batchSize) id FROM result"
                            + " WHERE facility_id = :facilityId AND report_id = :reportId ORDER BY id)")),
            new Step("patient_category_count",
                    "DELETE FROM patient_category_count WHERE id IN (SELECT TOP (:batchSize) id"
                            + " FROM patient_category_count"
                            + " WHERE facility_id = :facilityId AND report_id = :reportId)"),
            // A result can have any number of findings, so findings are deleted in batches of their own first.
            // Rubric results are matched on the report id alone. The REST endpoint can save one with a report id
            // and no facility id, and a report id is a report schedule's GUID, so it names one report by itself.
            new Step("rubric_finding",
                    "DELETE FROM rubric_finding WHERE finding_id IN (SELECT TOP (:batchSize) f.finding_id"
                            + " FROM rubric_finding f JOIN rubric_result r ON r.result_id = f.result_id"
                            + " WHERE r.report_id = :reportId)"),
            new Step("rubric_result",
                    "DELETE FROM rubric_result WHERE result_id IN (SELECT TOP (:batchSize) result_id FROM rubric_result"
                            + " WHERE report_id = :reportId)"),
            new Step("legacy_shadow_finding",
                    "DELETE FROM legacy_shadow_finding WHERE finding_id IN (SELECT TOP (:batchSize) f.finding_id"
                            + " FROM legacy_shadow_finding f JOIN legacy_shadow_result r ON r.result_id = f.result_id"
                            + " WHERE r.facility_id = :facilityId AND r.report_id = :reportId)"),
            new Step("legacy_shadow_result",
                    "DELETE FROM legacy_shadow_result WHERE result_id IN (SELECT TOP (:batchSize) result_id"
                            + " FROM legacy_shadow_result WHERE facility_id = :facilityId AND report_id = :reportId)"),
            new Step("shadow_comparison_result",
                    "DELETE FROM shadow_comparison_result WHERE id IN (SELECT TOP (:batchSize) id"
                            + " FROM shadow_comparison_result"
                            + " WHERE facility_id = :facilityId AND report_id = :reportId)"));

    // The status row goes last: while it exists the report still reads as one whose counts were written.
    private static final List<Step> STORED_COUNTS = List.of(
            new Step("report_category_count",
                    "DELETE FROM report_category_count WHERE id IN (SELECT TOP (:batchSize) id"
                            + " FROM report_category_count WHERE facility_id = :facilityId AND report_id = :reportId)"),
            new Step("report_category_count_status",
                    "DELETE FROM report_category_count_status WHERE id IN (SELECT TOP (:batchSize) id"
                            + " FROM report_category_count_status"
                            + " WHERE facility_id = :facilityId AND report_id = :reportId)"));

    private final NamedParameterJdbcTemplate jdbc;
    private final TransactionTemplate transactionTemplate;
    private final int batchSize;

    @Autowired
    public ReportResultsDeletionService(JdbcTemplate jdbc, PlatformTransactionManager transactionManager) {
        this(jdbc, transactionManager, DEFAULT_BATCH_SIZE);
    }

    ReportResultsDeletionService(JdbcTemplate jdbc, PlatformTransactionManager transactionManager, int batchSize) {
        Assert.isTrue(batchSize > 0, "batchSize must be positive");
        this.jdbc = new NamedParameterJdbcTemplate(jdbc);
        this.transactionTemplate = new TransactionTemplate(transactionManager);
        this.batchSize = batchSize;
    }

    /**
     * Deletes the report's validation results, and on {@link RetentionMode#PURGE} its stored category counts as
     * well.
     *
     * @return the number of rows deleted, across every table
     * @throws ReportDataDeletionException when a batch fails; it carries the number of rows deleted before that
     * @throws CancellationException       when the thread is interrupted between batches, as on shutdown
     */
    public long deleteReportResults(String facilityId, String reportId, RetentionMode mode) {
        Assert.hasText(facilityId, "facilityId is required");
        Assert.hasText(reportId, "reportId is required");
        Assert.notNull(mode, "mode is required");

        List<Step> steps = new ArrayList<>(FINDINGS);
        if (mode == RetentionMode.PURGE) {
            steps.addAll(STORED_COUNTS);
        }

        long deleted = 0;
        try {
            for (Step step : steps) {
                int lastCount;
                do {
                    // A delete of a large report can outlast shutdown's grace period; stop between batches.
                    if (Thread.currentThread().isInterrupted()) {
                        throw new CancellationException("Interrupted while deleting from " + step.table());
                    }
                    int[] counts = deleteBatch(step, facilityId, reportId);
                    // Counted only here, after the batch has committed.
                    for (int count : counts) {
                        deleted += count;
                    }
                    lastCount = counts[counts.length - 1];
                } while (lastCount >= batchSize);
            }
        } catch (CancellationException e) {
            // Shutdown, not a failure of this report: the caller must not report it as one.
            throw e;
        } catch (RuntimeException e) {
            throw new ReportDataDeletionException(deleted, e);
        }
        logger.info("Deleted {} validation rows mode={} facility={} report={}",
                deleted,
                mode,
                LogUtils.sanitize(facilityId),
                LogUtils.sanitize(reportId));
        return deleted;
    }

    private int[] deleteBatch(Step step, String facilityId, String reportId) {
        Map<String, Object> parameters = Map.of(
                "batchSize", batchSize,
                "facilityId", facilityId,
                "reportId", reportId);
        return transactionTemplate.execute(transaction -> step.statements().stream()
                .mapToInt(statement -> jdbc.update(statement, parameters))
                .toArray());
    }
}
