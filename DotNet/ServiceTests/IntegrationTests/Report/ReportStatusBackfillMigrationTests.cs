using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report;

/// <summary>
/// Proves the LEGLINK-1224 backfill on real SQL Server: reports and patients from before status events
/// were tracked get the new statuses by the mapping in dev-docs/report-status-backfill.md, and rows a
/// status event already wrote are left alone. Rows are seeded at the previous migration, where the new
/// columns already exist, so both blank and already-tracked rows can be set up.
/// </summary>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class ReportStatusBackfillMigrationTests
{
    private const string PreviousMigration = "20261208165751_EnsureUniqueReportEntryPerSchedulePatient";

    private static readonly DateTime CreateDate = new(2026, 1, 10, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EventDate = new(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset PeriodStart = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PeriodEnd = new(2026, 2, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly IServiceScopeFactory _scopeFactory;

    public ReportStatusBackfillMigrationTests(ReportSqlServerIntegrationTestFixture fixture)
    {
        _scopeFactory = fixture.ScopeFactory;
    }

    /// <summary>
    /// One report as it was before the migration, and the status it must have afterwards.
    /// <paramref name="TrackedStatus"/> is null for a report from before status tracking.
    /// </summary>
    public sealed record ReportCase(string Name,
                                    string OldStatus,
                                    bool IsDeleted,
                                    bool EndOfPeriodJobHasRun,
                                    string? TrackedStatus,
                                    ReportStatus Expected)
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    /// <summary>
    /// One patient as it was before the migration, and what it must hold afterwards.
    /// <paramref name="TrackedStatus"/> is null for a patient from before status tracking, and
    /// <paramref name="ValidationEvent"/> is the result a validation event already recorded, if any.
    /// </summary>
    public sealed record PatientCase(string Name,
                                     string OldReportingStatus,
                                     string? OldSubmissionStatus,
                                     string? TrackedStatus,
                                     bool? ValidationEvent,
                                     PatientReportingStatus Expected,
                                     bool? ExpectedValidationPassed)
    {
        public Guid Id { get; } = Guid.NewGuid();
    }

    private static List<ReportCase> ReportCases() =>
    [
        new("new", "New", false, true, null, ReportStatus.Pending),
        new("scheduled", "Scheduled", false, false, null, ReportStatus.Pending),
        new("end of period", "EndOfPeriod", false, true, null, ReportStatus.Pending),
        new("submitted", "Submitted", false, true, null, ReportStatus.Completed),
        new("completed not submitted", "CompletedNotSubmitted", false, true, null, ReportStatus.CompletedNotSubmitted),

        // Deleted while in progress: an aborted report.
        new("deleted at end of period", "EndOfPeriod", true, true, null, ReportStatus.Canceled),
        new("deleted ad hoc in progress", "New", true, true, null, ReportStatus.Canceled),
        new("tracked, deleted at end of period", "EndOfPeriod", true, true, "Pending", ReportStatus.Canceled),

        // Deleted, but not while in progress: these can still be restored.
        new("deleted before its period ended", "Scheduled", true, false, null, ReportStatus.Pending),
        new("deleted after submitting", "Submitted", true, true, null, ReportStatus.Completed),
        new("deleted after completing without submitting", "CompletedNotSubmitted", true, true, null, ReportStatus.CompletedNotSubmitted),

        // The status calculation skips deleted reports, so a finished report deleted soon after can
        // still read Pending. The old status says it finished, so it must not become Canceled.
        new("tracked, deleted after submitting, still pending", "Submitted", true, true, "Pending", ReportStatus.Pending),
        new("tracked, deleted while scheduled", "Scheduled", true, true, "Pending", ReportStatus.Pending),

        // Finished by the new status and then deleted, with an old status that never caught up: only
        // a Pending report can become Canceled.
        new("tracked failure, deleted", "EndOfPeriod", true, true, "Failure", ReportStatus.Failure),
        new("tracked completed, deleted", "EndOfPeriod", true, true, "Completed", ReportStatus.Completed),

        // Already tracked and not deleted: left alone.
        new("tracked, in progress", "EndOfPeriod", false, true, "Pending", ReportStatus.Pending),
        new("tracked, failure", "EndOfPeriod", false, true, "Failure", ReportStatus.Failure),
    ];

    private static List<PatientCase> PatientCases() =>
    [
        // The six pairs the service writes.
        new("passed, submitted", "PassedValidation", "Submitted", null, null, PatientReportingStatus.Submitted, true),
        new("failed, submitted", "FailedValidation", "Submitted", null, null, PatientReportingStatus.Submitted, false),
        new("passed, not submitted", "PassedValidation", "NotSubmitted", null, null, PatientReportingStatus.NotSubmitted, true),
        new("failed, not submitted", "FailedValidation", "NotSubmitted", null, null, PatientReportingStatus.NotSubmitted, false),
        new("not reportable", "NotReportable", "NotEligable", null, null, PatientReportingStatus.NotReportable, null),
        new("passed, submitting", "PassedValidation", "Submitting", null, null, PatientReportingStatus.Submission, true),
        new("failed, submitting", "FailedValidation", "Submitting", null, null, PatientReportingStatus.Submission, false),
        new("pending validation", "PendingValidation", "PendingValidation", null, null, PatientReportingStatus.Validation, null),
        new("patient identified", "PatientIdentified", null, null, null, PatientReportingStatus.PatientIdentified, null),

        // Validated, with any other submission status: back to Validation, never a final status.
        new("passed, failed submission", "PassedValidation", "FailedSubmission", null, null, PatientReportingStatus.Validation, true),
        new("passed, pending validation", "PassedValidation", "PendingValidation", null, null, PatientReportingStatus.Validation, true),
        new("failed, no submission status", "FailedValidation", null, null, null, PatientReportingStatus.Validation, false),

        // Any other pair: PatientIdentified, never a final status.
        new("not reportable, no submission status", "NotReportable", null, null, null, PatientReportingStatus.PatientIdentified, null),
        new("pending validation, submitted", "PendingValidation", "Submitted", null, null, PatientReportingStatus.PatientIdentified, null),
        new("patient identified, submitted", "PatientIdentified", "Submitted", null, null, PatientReportingStatus.PatientIdentified, null),

        // Already tracked by a status event: the status is left alone.
        new("tracked failed", "PendingValidation", "PendingValidation", "Failed", null, PatientReportingStatus.Failed, null),
        // Validated before tracking began, then moved on by a later event: only the result is filled.
        new("tracked submitted, validated earlier", "PassedValidation", "Submitted", "Submitted", null, PatientReportingStatus.Submitted, true),
        // A validation event already recorded a result: it wins over the old status.
        new("tracked, validation event failed", "PassedValidation", "Submitting", "Submission", false, PatientReportingStatus.Submission, false),
        new("blank status, validation event passed", "FailedValidation", "Submitted", null, true, PatientReportingStatus.Submitted, true),
    ];

    [Fact]
    public async Task Up_ReportsFromBeforeStatusTracking_GetTheMappedStatus()
    {
        var facilityId = $"backfill-{Guid.NewGuid():N}";
        var cases = ReportCases();

        await BackfillAsync(async context =>
        {
            foreach (var reportCase in cases)
            {
                await InsertScheduleAsync(context, reportCase.Id, facilityId, reportCase.OldStatus,
                    reportCase.IsDeleted, reportCase.EndOfPeriodJobHasRun, reportCase.TrackedStatus);
            }
        });

        using var scope = _scopeFactory.CreateScope();
        var readContext = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var rows = await readContext.ReportSchedule
            .AsNoTracking()
            .Where(r => r.FacilityId == facilityId)
            .ToDictionaryAsync(r => r.Id);

        Assert.Equal(cases.Count, rows.Count);
        Assert.All(cases, reportCase =>
        {
            var row = rows[reportCase.Id];
            Assert.True(reportCase.Expected == row.ReportStatus,
                $"{reportCase.Name}: expected {reportCase.Expected}, was {row.ReportStatus}");
            // The old status is only read.
            Assert.Equal(reportCase.OldStatus, row.Status.ToString());
        });

        Assert.Equal(0, await readContext.ReportSchedule.CountAsync(r => r.ReportStatus == null));
    }

    [Fact]
    public async Task Up_PatientsFromBeforeStatusTracking_GetTheMappedStatusAndValidationResult()
    {
        var facilityId = $"backfill-{Guid.NewGuid():N}";
        var scheduleId = Guid.NewGuid();
        var cases = PatientCases();

        await BackfillAsync(async context =>
        {
            await InsertScheduleAsync(context, scheduleId, facilityId, "EndOfPeriod", false, true, null);
            foreach (var patientCase in cases)
            {
                await InsertEntryAsync(context, patientCase, facilityId, scheduleId);
            }
        });

        await AssertPatientsAsync(facilityId, cases);

        using var scope = _scopeFactory.CreateScope();
        var readContext = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        Assert.Equal(0, await readContext.ReportEntry.CountAsync(e => e.PatientReportingStatus == null));
    }

    /// <summary>
    /// A status event that arrives after the backfill wins, and running the backfill again does not put
    /// the backfilled values back.
    /// </summary>
    [Fact]
    public async Task Up_RunAgainAfterLaterEvents_ChangesNothing()
    {
        var facilityId = $"backfill-{Guid.NewGuid():N}";
        var scheduleId = Guid.NewGuid();
        var deletedInProgress = new ReportCase("deleted at end of period", "EndOfPeriod", true, true, null, ReportStatus.Canceled);
        var cases = PatientCases();
        var movedOn = cases.Single(c => c.Name == "passed, submitting");

        await BackfillAsync(async context =>
        {
            await InsertScheduleAsync(context, scheduleId, facilityId, "EndOfPeriod", false, true, null);
            await InsertScheduleAsync(context, deletedInProgress.Id, facilityId, deletedInProgress.OldStatus,
                deletedInProgress.IsDeleted, deletedInProgress.EndOfPeriodJobHasRun, deletedInProgress.TrackedStatus);
            foreach (var patientCase in cases)
            {
                await InsertEntryAsync(context, patientCase, facilityId, scheduleId);
            }
        });

        await BackfillAsync(async context =>
        {
            // What later events would do: the patient fails submission, and a new validation fails.
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 UPDATE [ReportEntry]
                 SET [PatientReportingStatus] = 'Failed', [PatientReportingStatusUpdatedOn] = {EventDate},
                     [ValidationPassed] = 0, [ValidationResultUpdatedOn] = {EventDate}
                 WHERE [Id] = {movedOn.Id};
                 """);
        });

        var expected = cases
            .Select(c => c.Id == movedOn.Id
                ? c with { Expected = PatientReportingStatus.Failed, ExpectedValidationPassed = false }
                : c)
            .ToList();
        await AssertPatientsAsync(facilityId, expected);

        using var scope = _scopeFactory.CreateScope();
        var readContext = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var canceled = await readContext.ReportSchedule.AsNoTracking().SingleAsync(r => r.Id == deletedInProgress.Id);
        Assert.Equal(ReportStatus.Canceled, canceled.ReportStatus);
    }

    /// <summary>
    /// The patient table is walked in batches. More rows than one batch holds must all be filled.
    /// </summary>
    [Fact]
    public async Task Up_MorePatientsThanOneBatch_LeavesNoneBlank()
    {
        const int patientCount = 4500;
        var facilityId = $"backfill-{Guid.NewGuid():N}";
        var scheduleId = Guid.NewGuid();

        await BackfillAsync(async context =>
        {
            await InsertScheduleAsync(context, scheduleId, facilityId, "Submitted", false, true, null);
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO [ReportEntry]
                     ([Id], [CreateDate], [FacilityId], [ReportScheduleId], [PatientId], [ReportingStatus], [SubmissionStatus])
                 SELECT NEWID(), {CreateDate}, {facilityId}, {scheduleId}, CONCAT('patient-', numbers.[Number]),
                        'PassedValidation', 'Submitted'
                 FROM (SELECT TOP ({patientCount}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS [Number]
                       FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers;
                 """);
        });

        using var scope = _scopeFactory.CreateScope();
        var readContext = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var patients = readContext.ReportEntry.AsNoTracking().Where(e => e.FacilityId == facilityId);

        Assert.Equal(patientCount, await patients.CountAsync());
        Assert.Equal(patientCount, await patients.CountAsync(e =>
            e.PatientReportingStatus == PatientReportingStatus.Submitted && e.ValidationPassed == true));
    }

    /// <summary>
    /// Rolls the database back to the migration before the backfill, seeds it, and applies the backfill.
    /// </summary>
    private async Task BackfillAsync(Func<ReportDbContext, Task> seed)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var migrator = context.Database.GetService<IMigrator>();

        await migrator.MigrateAsync(PreviousMigration);
        try
        {
            await seed(context);
        }
        finally
        {
            // Leave the schema at the latest migration for the other tests on this fixture.
            await migrator.MigrateAsync();
        }
    }

    private async Task AssertPatientsAsync(string facilityId, List<PatientCase> expected)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var rows = await context.ReportEntry
            .AsNoTracking()
            .Where(e => e.FacilityId == facilityId)
            .ToDictionaryAsync(e => e.Id);

        Assert.Equal(expected.Count, rows.Count);
        Assert.All(expected, patientCase =>
        {
            var row = rows[patientCase.Id];

            Assert.True(patientCase.Expected == row.PatientReportingStatus,
                $"{patientCase.Name}: expected status {patientCase.Expected}, was {row.PatientReportingStatus}");
            Assert.True(patientCase.ExpectedValidationPassed == row.ValidationPassed,
                $"{patientCase.Name}: expected validation passed {patientCase.ExpectedValidationPassed}, was {row.ValidationPassed}");

            // The old statuses are only read.
            Assert.Equal(patientCase.OldReportingStatus, row.ReportingStatus.ToString());
            Assert.Equal(patientCase.OldSubmissionStatus, row.SubmissionStatus?.ToString());
        });
    }

    /// <summary>
    /// Raw SQL so a row can be seeded exactly as an older version of the service left it.
    /// </summary>
    private static Task InsertScheduleAsync(ReportDbContext context,
                                            Guid id,
                                            string facilityId,
                                            string oldStatus,
                                            bool isDeleted,
                                            bool endOfPeriodJobHasRun,
                                            string? trackedStatus)
    {
        return context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO [ReportSchedule]
                 ([Id], [CreateDate], [FacilityId], [ReportStartDate], [ReportEndDate], [EnableSubmission],
                  [EndOfReportPeriodJobHasRun], [Frequency], [Status], [IsDeleted], [ReportStatus])
             VALUES
                 ({id}, {CreateDate}, {facilityId}, {PeriodStart}, {PeriodEnd}, 1,
                  {endOfPeriodJobHasRun}, 'Monthly', {oldStatus}, {isDeleted}, {trackedStatus});
             """);
    }

    private static Task InsertEntryAsync(ReportDbContext context, PatientCase patientCase, string facilityId, Guid scheduleId)
    {
        DateTime? trackedOn = patientCase.TrackedStatus is null ? null : EventDate;
        DateTime? validatedOn = patientCase.ValidationEvent is null ? null : EventDate;

        return context.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO [ReportEntry]
                 ([Id], [CreateDate], [FacilityId], [ReportScheduleId], [PatientId], [ReportingStatus],
                  [SubmissionStatus], [PatientReportingStatus], [PatientReportingStatusUpdatedOn],
                  [ValidationPassed], [ValidationResultUpdatedOn])
             VALUES
                 ({patientCase.Id}, {CreateDate}, {facilityId}, {scheduleId}, {patientCase.Name},
                  {patientCase.OldReportingStatus}, {patientCase.OldSubmissionStatus}, {patientCase.TrackedStatus},
                  {trackedOn}, {patientCase.ValidationEvent}, {validatedOn});
             """);
    }
}
