using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LantanaGroup.Link.Report.Migrations
{
    /// <summary>
    /// Fills the report and patient statuses added by <c>AddReportLifecycleStatus</c> for rows that
    /// existed before status events were tracked (LEGLINK-1224). The old status columns are read and
    /// never changed. See dev-docs/report-status-backfill.md for the mapping and the reasons behind it.
    /// </summary>
    public partial class BackfillReportLifecycleStatus : Migration
    {
        // Each statement runs through EXEC so it is not compiled with the rest of its batch: the
        // generated idempotent script adds these columns earlier in the same batch, and SQL Server
        // rejects a batch that names a column which does not exist yet.

        private const string BackfillReportStatusSql =
            "EXEC(N'UPDATE [ReportSchedule] " +
            "SET [ReportStatus] = CASE [Status] " +
            "WHEN ''Submitted'' THEN ''Completed'' " +
            "WHEN ''CompletedNotSubmitted'' THEN ''CompletedNotSubmitted'' " +
            // New, Scheduled, EndOfPeriod, and any value this migration does not know.
            "ELSE ''Pending'' END " +
            "WHERE [ReportStatus] IS NULL;')";

        // A report deleted while it was in progress is an aborted report. Canceled cannot be undone,
        // so it is written only where the old status agrees: New and EndOfPeriod are the two the old
        // restore rule refuses as "deleted mid flight". A deleted report can also read Pending
        // without having been in progress, because the status calculation skips deleted reports.
        // This is the one rule that also applies to reports created after status tracking began.
        private const string MarkAbortedReportsCanceledSql =
            "EXEC(N'UPDATE [ReportSchedule] " +
            "SET [ReportStatus] = ''Canceled'' " +
            "WHERE [IsDeleted] = 1 " +
            "AND [ReportStatus] = ''Pending'' " +
            "AND [EndOfReportPeriodJobHasRun] = 1 " +
            "AND [Status] IN (''New'', ''EndOfPeriod'');')";

        // ReportEntry holds one row per patient per report, so it is walked in primary key order, a
        // batch at a time: @from and @to are the first and last key of the batch, and every lookup
        // is a seek on the key. Each batch is its own transaction (the statement runs outside the
        // migration's transaction) and is kept small so SQL Server does not lock the whole table.
        // A run that stops part way is safe to start again: only blank values are filled.
        //
        // The patient status comes from the pair of old statuses. An unclear pair always gets a
        // status that is still in progress, because the patient's next status event corrects an
        // in-progress status and never corrects a final one.
        private const string BackfillPatientStatusSql =
            "EXEC(N'" +
            "DECLARE @batchSize int = 2000; " +
            "DECLARE @from uniqueidentifier = (SELECT MIN([Id]) FROM [ReportEntry]); " +
            "DECLARE @to uniqueidentifier; " +
            "WHILE @from IS NOT NULL " +
            "BEGIN " +
                "SELECT @to = MAX(batch.[Id]) " +
                "FROM (SELECT TOP (@batchSize) [Id] FROM [ReportEntry] " +
                      "WHERE [Id] >= @from " +
                      "ORDER BY [Id]) AS batch; " +
                "UPDATE [ReportEntry] " +
                "SET [PatientReportingStatus] = CASE " +
                    "WHEN [PatientReportingStatus] IS NOT NULL THEN [PatientReportingStatus] " +
                    "WHEN [ReportingStatus] IN (''PassedValidation'', ''FailedValidation'') THEN " +
                        "CASE [SubmissionStatus] " +
                            "WHEN ''Submitted'' THEN ''Submitted'' " +
                            "WHEN ''NotSubmitted'' THEN ''NotSubmitted'' " +
                            "WHEN ''Submitting'' THEN ''Submission'' " +
                            // Validated, with a submission status that is blank or not expected.
                            "ELSE ''Validation'' END " +
                    "WHEN [ReportingStatus] = ''NotReportable'' AND [SubmissionStatus] = ''NotEligable'' THEN ''NotReportable'' " +
                    "WHEN [ReportingStatus] = ''PendingValidation'' AND [SubmissionStatus] = ''PendingValidation'' THEN ''Validation'' " +
                    // PatientIdentified with no submission status, and every pair not listed above.
                    "ELSE ''PatientIdentified'' END, " +
                // The validation result has its own blank: a patient validated before status
                // tracking began can already have a status from a later event. The result date is
                // left blank, so a validation event that arrives later still wins.
                "[ValidationPassed] = CASE " +
                    "WHEN [ValidationPassed] IS NOT NULL OR [ValidationResultUpdatedOn] IS NOT NULL THEN [ValidationPassed] " +
                    "WHEN [ReportingStatus] = ''PassedValidation'' THEN CAST(1 AS bit) " +
                    "WHEN [ReportingStatus] = ''FailedValidation'' THEN CAST(0 AS bit) " +
                    "ELSE NULL END " +
                "WHERE [Id] >= @from AND [Id] <= @to " +
                "AND ([PatientReportingStatus] IS NULL " +
                     "OR ([ValidationPassed] IS NULL AND [ValidationResultUpdatedOn] IS NULL " +
                         "AND [ReportingStatus] IN (''PassedValidation'', ''FailedValidation''))); " +
                // The first key after this batch, or NULL when the table is finished.
                "SET @from = (SELECT MIN([Id]) FROM [ReportEntry] WHERE [Id] > @to); " +
            "END')";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(BackfillReportStatusSql);
            migrationBuilder.Sql(MarkAbortedReportsCanceledSql);
            migrationBuilder.Sql(BackfillPatientStatusSql, suppressTransaction: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo. The old status columns were not changed, so the previous version of
            // the service reads what it always read. The new columns keep their values: a backfilled
            // value cannot be told apart from one a status event wrote, and the previous version
            // already works with these columns filled in.
        }
    }
}
