using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Quartz;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class ReportStatusManagerTests
{
    [Theory]
    [InlineData(true, true, true, PatientReportingStatus.PatientIdentified,
        PatientReportingStatus.Submission, ReportStatus.Pending)]
    [InlineData(false, true, true, PatientReportingStatus.NotSubmitted,
        PatientReportingStatus.NotSubmitted, ReportStatus.CompletedNotSubmitted)]
    [InlineData(false, true, true, PatientReportingStatus.PatientIdentified,
        PatientReportingStatus.NotSubmitted, ReportStatus.Pending)]
    [InlineData(false, true, true, PatientReportingStatus.Submitted,
        PatientReportingStatus.NotSubmitted, ReportStatus.Pending)]
    [InlineData(true, false, false, PatientReportingStatus.NotSubmitted,
        PatientReportingStatus.Failed, ReportStatus.Failure)]
    [InlineData(false, false, false, PatientReportingStatus.NotSubmitted,
        PatientReportingStatus.Failed, ReportStatus.Failure)]
    public async Task UpdateReportStatusAsync_UsesScheduleSettingAfterSuccessfulValidation(
        bool enableSubmission, bool isSuccess, bool includeValidation, PatientReportingStatus otherEntryStatus,
        PatientReportingStatus expectedStatus, ReportStatus expectedScheduleStatus)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = enableSubmission };
        var entry = new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule };
        var otherEntry = new ReportEntry
        {
            FacilityId = schedule.FacilityId,
            PatientId = "patient-b",
            ReportSchedule = schedule,
            PatientReportingStatus = otherEntryStatus
        };
        dbContext.ReportEntry.AddRange(entry, otherEntry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var manager = new ReportStatusManager(dbContext);
        await manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = PatientReportingStatus.Validation,
            IsSuccess = isSuccess,
            CorrelationId = "correlation-a",
            Timestamp = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
            ValidationResult = includeValidation ? new ValidationResult { Passed = false, MessageCount = 0 } : null
        }, cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(row => row.Id == entry.Id, cancellationToken);
        Assert.Equal(expectedStatus, current.PatientReportingStatus);
        Assert.Equal(includeValidation ? (bool?)false : null, current.ValidationPassed);
        Assert.Equal(includeValidation ? (long?)0 : null, current.ValidationMessageCount);
        Assert.Equal(ReportStatus.Pending, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        Assert.Equal(expectedStatus == PatientReportingStatus.Submission ? 0 : 1,
            await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));

        await RunRollupAsync(dbContext);
        Assert.Equal(expectedScheduleStatus, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        var storedStatus = await dbContext.Database.SqlQueryRaw<string>("SELECT [ReportStatus] AS [Value] FROM [ReportSchedule]")
            .SingleAsync(cancellationToken);
        Assert.Equal(expectedScheduleStatus.ToString(), storedStatus);
        Assert.Empty(await dbContext.ReportScheduleStatusRefreshRequest.ToListAsync(cancellationToken));
    }

    [Fact]
    public async Task UpdateReportStatusAsync_KeepsFirstTerminalStatusAndTracksValidationIndependently()
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = true };
        var entry = new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule };
        dbContext.ReportEntry.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var initialStatus = await dbContext.ReportEntry.Select(row => row.PatientReportingStatus).SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.PatientIdentified, initialStatus);

        var manager = new ReportStatusManager(dbContext);
        var newest = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(-5));
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest), cancellationToken);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Submission, newest.AddMinutes(-2)), cancellationToken);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-1),
            new ValidationResult { Passed = false, MessageCount = 0 }), cancellationToken);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-2),
            new ValidationResult { Passed = true, MessageCount = 10 }), cancellationToken);
        var afterLateValidation = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submitted, afterLateValidation.PatientReportingStatus);
        Assert.Equal(newest.AddMinutes(-2).UtcDateTime, afterLateValidation.PatientReportingStatusUpdatedOn);

        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(1)), cancellationToken);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.Submission, newest.AddMinutes(2),
            isSuccess: false), cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submitted, current.PatientReportingStatus);
        Assert.Equal(newest.AddMinutes(-2).UtcDateTime, current.PatientReportingStatusUpdatedOn);
        Assert.False(current.ValidationPassed);
        Assert.Equal(0L, current.ValidationMessageCount);
        Assert.Equal(newest.AddMinutes(-1).UtcDateTime, current.ValidationResultUpdatedOn);

        var history = await dbContext.ReportEntryPatientStatusHistory.ToListAsync(cancellationToken);
        Assert.Equal(6, history.Count);
        Assert.All(history, item => Assert.Equal(entry.Id, item.ReportEntryId));
        Assert.Contains(history, item => item.Status == PatientReportingStatus.Validation &&
            item.OccurredAt == newest.AddMinutes(-2).UtcDateTime);

        Assert.Equal(1, await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        var storedStatus = await dbContext.Database.SqlQueryRaw<string>("SELECT [ReportStatus] AS [Value] FROM [ReportSchedule]")
            .SingleAsync(cancellationToken);
        Assert.Equal(nameof(ReportStatus.Completed), storedStatus);

        var entryManager = new ReportEntryManager(dbContext, Mock.Of<IReportServiceMetrics>(), NullLogger<ReportEntryManager>.Instance);
        await entryManager.AddAsync(new ReportEntryModel
        {
            FacilityId = schedule.FacilityId,
            ReportScheduleId = schedule.Id,
            PatientId = "patient-b"
        }, cancellationToken);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Pending, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));

        var secondSubmission = CreateUpdate(PatientReportingStatus.Submission, newest);
        secondSubmission.PatientId = "patient-b";
        await manager.UpdateReportEntryStatusAsync(secondSubmission, cancellationToken);
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));

        ReportStatusUpdatedValue CreateUpdate(PatientReportingStatus status, DateTimeOffset timestamp,
            ValidationResult? validationResult = null, bool isSuccess = true) => new()
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = status,
            IsSuccess = isSuccess,
            CorrelationId = "correlation-a",
            Timestamp = timestamp,
            ValidationResult = validationResult
        };
    }

    [Fact]
    public async Task UpdateReportEntryStatusAsync_RollsBackPatientUpdateWhenEnqueueFails()
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = true };
        dbContext.ReportEntry.Add(new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule });
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_queue_insert BEFORE INSERT ON ReportScheduleStatusRefreshRequest
            BEGIN
                SELECT RAISE(ABORT, 'Test queue insert failure');
            END;
            """, cancellationToken);

        var manager = new ReportStatusManager(dbContext);
        await Assert.ThrowsAsync<DbUpdateException>(() => manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = "patient-a",
            Status = PatientReportingStatus.Submission,
            IsSuccess = true,
            CorrelationId = "correlation-a",
            Timestamp = DateTimeOffset.UtcNow
        }, cancellationToken));

        Assert.Equal(PatientReportingStatus.PatientIdentified,
            await dbContext.ReportEntry.Select(row => row.PatientReportingStatus).SingleAsync(cancellationToken));
        Assert.False(await dbContext.ReportEntryPatientStatusHistory.AnyAsync(cancellationToken));
        Assert.False(await dbContext.ReportScheduleStatusRefreshRequest.AnyAsync(cancellationToken));
    }

    [Fact]
    public async Task RollupJob_RetriesFailedBatchAndRetainsRequestsAddedDuringRefresh()
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var scheduleId = Guid.NewGuid();
        dbContext.ReportEntry.Add(new ReportEntry
        {
            FacilityId = "facility-a",
            PatientId = "patient-a",
            PatientReportingStatus = PatientReportingStatus.Submitted,
            ReportSchedule = new ReportSchedule { Id = scheduleId, FacilityId = "facility-a" }
        });
        dbContext.ReportScheduleStatusRefreshRequest.AddRange(
            new ReportScheduleStatusRefreshRequest { ReportScheduleId = scheduleId },
            new ReportScheduleStatusRefreshRequest { ReportScheduleId = scheduleId });
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        await dbContext.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER enqueue_during_rollup AFTER UPDATE OF ReportStatus ON ReportSchedule
            BEGIN
                INSERT INTO ReportScheduleStatusRefreshRequest (ReportScheduleId) VALUES (NEW.Id);
            END;
            CREATE TRIGGER reject_queue_delete BEFORE DELETE ON ReportScheduleStatusRefreshRequest
            BEGIN
                SELECT RAISE(ABORT, 'Test queue delete failure');
            END;
            """, cancellationToken);

        await Assert.ThrowsAsync<SqliteException>(() => RunRollupAsync(dbContext));
        Assert.Equal(ReportStatus.Pending, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        Assert.Equal(2, await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));

        await dbContext.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_queue_delete", cancellationToken);
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        Assert.Equal(scheduleId, await dbContext.ReportScheduleStatusRefreshRequest.Select(row => row.ReportScheduleId).SingleAsync(cancellationToken));
    }

    private static Task RunRollupAsync(ReportDbContext dbContext) =>
        new ReportScheduleStatusRollupJob(dbContext, NullLogger<ReportScheduleStatusRollupJob>.Instance)
            .Execute(Mock.Of<IJobExecutionContext>());
}
