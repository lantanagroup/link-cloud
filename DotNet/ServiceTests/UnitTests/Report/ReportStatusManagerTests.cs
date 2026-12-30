using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Jobs;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Utilities;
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
    [InlineData(false, true, true, PatientReportingStatus.NotReportable,
        PatientReportingStatus.NotSubmitted, ReportStatus.CompletedNotSubmitted)]
    [InlineData(false, true, true, PatientReportingStatus.PatientIdentified,
        PatientReportingStatus.NotSubmitted, ReportStatus.Pending)]
    [InlineData(false, true, true, PatientReportingStatus.Submitted,
        PatientReportingStatus.NotSubmitted, ReportStatus.Pending)]
    [InlineData(true, false, false, PatientReportingStatus.NotSubmitted,
        PatientReportingStatus.Failed, ReportStatus.Failure)]
    [InlineData(false, false, false, PatientReportingStatus.NotSubmitted,
        PatientReportingStatus.Failed, ReportStatus.Failure)]
    [InlineData(true, false, false, PatientReportingStatus.PatientIdentified,
        PatientReportingStatus.Failed, ReportStatus.Pending)]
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

        var schedule = new ReportSchedule
        {
            FacilityId = "facility-a", EnableSubmission = enableSubmission, EndOfReportPeriodJobHasRun = true
        };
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

        var manager = new ReportStatusManager(dbContext, CreateScheduleManager(dbContext));
        await manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = PatientReportingStatus.Validation,
            IsSuccess = isSuccess,
            ErrorMessage = isSuccess ? null : "Validation could not complete.",
            CorrelationId = "correlation-a",
            Timestamp = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
            ValidationResult = includeValidation ? new ValidationResult { Passed = false, MessageCount = 0 } : null
        }, cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(row => row.Id == entry.Id, cancellationToken);
        Assert.Equal(expectedStatus, current.PatientReportingStatus);
        Assert.Equal(isSuccess ? null : "Validation could not complete.", current.ErrorMessage);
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

        var schedule = new ReportSchedule
        {
            FacilityId = "facility-a", EnableSubmission = true, EndOfReportPeriodJobHasRun = true
        };
        var entry = new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule };
        dbContext.ReportEntry.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var initialStatus = await dbContext.ReportEntry.Select(row => row.PatientReportingStatus).SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.PatientIdentified, initialStatus);

        var scheduleManager = CreateScheduleManager(dbContext);
        var manager = new ReportStatusManager(dbContext, scheduleManager);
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
            isSuccess: false, errorMessage: "Late submission failure."), cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submitted, current.PatientReportingStatus);
        Assert.Equal(newest.AddMinutes(-2).UtcDateTime, current.PatientReportingStatusUpdatedOn);
        Assert.False(current.ValidationPassed);
        Assert.Equal(0L, current.ValidationMessageCount);
        Assert.Equal(newest.AddMinutes(-1).UtcDateTime, current.ValidationResultUpdatedOn);
        Assert.Null(current.ErrorMessage);

        Assert.Equal(1, await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        var storedStatus = await dbContext.Database.SqlQueryRaw<string>("SELECT [ReportStatus] AS [Value] FROM [ReportSchedule]")
            .SingleAsync(cancellationToken);
        Assert.Equal(nameof(ReportStatus.Completed), storedStatus);

        var entryManager = new ReportEntryManager(dbContext, Mock.Of<IReportServiceMetrics>(),
            NullLogger<ReportEntryManager>.Instance, scheduleManager);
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
            ValidationResult? validationResult = null, bool isSuccess = true, string? errorMessage = null) => new()
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = status,
            IsSuccess = isSuccess,
            ErrorMessage = errorMessage,
            CorrelationId = "correlation-a",
            Timestamp = timestamp,
            ValidationResult = validationResult
        };
    }

    [Theory]
    [InlineData(PatientReportingStatus.Validation, PatientReportingStatus.Failed)]
    [InlineData(PatientReportingStatus.SupplementalEvaluation, PatientReportingStatus.Submission)]
    public async Task UpdateReportEntryStatusAsync_HandlesStageFailureAfterAdvancingToSubmission(
        PatientReportingStatus failedStage, PatientReportingStatus expectedStatus)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = true };
        var entry = new ReportEntry
        {
            FacilityId = schedule.FacilityId,
            PatientId = "patient-a",
            ReportSchedule = schedule,
            PatientReportingStatus = PatientReportingStatus.Validation
        };
        dbContext.ReportEntry.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var manager = new ReportStatusManager(dbContext, CreateScheduleManager(dbContext));
        var validatedAt = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        await manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            CorrelationId = "correlation-a",
            Status = PatientReportingStatus.Validation,
            Timestamp = validatedAt,
            IsSuccess = true
        }, cancellationToken);

        var afterValidation = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submission, afterValidation.PatientReportingStatus);

        var failedAt = validatedAt.AddMinutes(1);
        const string errorMessage = "Stage could not complete.";
        await manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            CorrelationId = "correlation-a",
            Status = failedStage,
            Timestamp = failedAt,
            IsSuccess = false,
            ErrorMessage = errorMessage
        }, cancellationToken);

        var current = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        var failureAccepted = expectedStatus == PatientReportingStatus.Failed;
        Assert.Equal(expectedStatus, current.PatientReportingStatus);
        Assert.Equal((failureAccepted ? failedAt : validatedAt).UtcDateTime, current.PatientReportingStatusUpdatedOn);
        Assert.Equal(failureAccepted ? errorMessage : null, current.ErrorMessage);
        Assert.Equal(failureAccepted ? 1 : 0,
            await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, null)]
    public async Task UpdateReportEntryStatusAsync_IgnoresEarlierStageWithNewerTimestamp(bool isSuccess, bool? reportable)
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

        var manager = new ReportStatusManager(dbContext, CreateScheduleManager(dbContext));
        var timestamp = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.SupplementalNormalization, timestamp), cancellationToken);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.InitialEvaluation, timestamp.AddMinutes(1),
            isSuccess, reportable), cancellationToken);

        var current = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.SupplementalEvaluation, current.PatientReportingStatus);
        Assert.Equal(timestamp.UtcDateTime, current.PatientReportingStatusUpdatedOn);
        Assert.Null(current.ErrorMessage);
        Assert.False(await dbContext.ReportScheduleStatusRefreshRequest.AnyAsync(cancellationToken));

        var evaluationCompletedAt = timestamp.AddSeconds(-1);
        await manager.UpdateReportEntryStatusAsync(CreateUpdate(PatientReportingStatus.SupplementalEvaluation, evaluationCompletedAt),
            cancellationToken);

        current = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Validation, current.PatientReportingStatus);
        Assert.Equal(evaluationCompletedAt.UtcDateTime, current.PatientReportingStatusUpdatedOn);

        ReportStatusUpdatedValue CreateUpdate(PatientReportingStatus status, DateTimeOffset occurredAt,
            bool succeeded = true, bool? isReportable = null) => new()
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            CorrelationId = "correlation-a",
            Status = status,
            Timestamp = occurredAt,
            IsSuccess = succeeded,
            Reportable = isReportable,
            ErrorMessage = succeeded ? null : "Earlier stage failed."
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

        var manager = new ReportStatusManager(dbContext, CreateScheduleManager(dbContext));
        await Assert.ThrowsAsync<DbUpdateException>(() => manager.UpdateReportEntryStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = "patient-a",
            Status = PatientReportingStatus.Submission,
            IsSuccess = false,
            ErrorMessage = "Submission could not complete.",
            CorrelationId = "correlation-a",
            Timestamp = DateTimeOffset.UtcNow
        }, cancellationToken));

        var current = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.PatientIdentified, current.PatientReportingStatus);
        Assert.Null(current.ErrorMessage);
        Assert.False(await dbContext.ReportScheduleStatusRefreshRequest.AnyAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true, PatientReportingStatus.Submitted, PatientReportingStatus.NotReportable, ReportStatus.Completed)]
    [InlineData(true, PatientReportingStatus.Submitted, PatientReportingStatus.Submitted, ReportStatus.Completed)]
    [InlineData(true, PatientReportingStatus.Failed, PatientReportingStatus.Submitted, ReportStatus.Failure)]
    [InlineData(true, PatientReportingStatus.Failed, null, ReportStatus.Pending)]
    [InlineData(false, PatientReportingStatus.NotReportable, PatientReportingStatus.NotReportable, ReportStatus.CompletedNotSubmitted)]
    [InlineData(true, null, null, ReportStatus.Completed)]
    [InlineData(false, null, null, ReportStatus.CompletedNotSubmitted)]
    public async Task RollupJob_ReevaluatesPatientStatusesWhenReportingPeriodCloses(bool enableSubmission,
        PatientReportingStatus? firstStatus, PatientReportingStatus? secondStatus, ReportStatus expectedStatus)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = enableSubmission };
        dbContext.ReportSchedule.Add(schedule);
        if (firstStatus.HasValue)
        {
            dbContext.ReportEntry.AddRange(
                new ReportEntry { ReportSchedule = schedule, FacilityId = schedule.FacilityId, PatientId = "patient-a", PatientReportingStatus = firstStatus },
                new ReportEntry { ReportSchedule = schedule, FacilityId = schedule.FacilityId, PatientId = "patient-b", PatientReportingStatus = secondStatus });
        }
        var scheduleManager = CreateScheduleManager(dbContext);
        scheduleManager.RequestStatusRefresh(schedule.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Pending, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        Assert.Empty(await dbContext.ReportScheduleStatusRefreshRequest.ToListAsync(cancellationToken));

        var closedSchedule = await scheduleManager.SingleAsync(row => row.Id == schedule.Id, cancellationToken);
        closedSchedule.EndOfReportPeriodJobHasRun = true;
        closedSchedule.Status = ScheduleStatus.EndOfPeriod;
        await scheduleManager.UpdateAsync(closedSchedule, cancellationToken);
        await scheduleManager.UpdateAsync(closedSchedule, cancellationToken);

        Assert.Equal(schedule.Id, await dbContext.ReportScheduleStatusRefreshRequest.Select(row => row.ReportScheduleId).SingleAsync(cancellationToken));
        await RunRollupAsync(dbContext);
        Assert.Equal(expectedStatus, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
    }

    [Theory]
    [InlineData(true, true, false, true, 1)]
    [InlineData(true, true, true, false, 1)]
    [InlineData(true, true, true, true, 0)]
    [InlineData(false, true, false, true, 1)]
    [InlineData(false, false, false, true, 0)]
    public async Task UpdateSchedule_QueuesStatusRefreshForClosureOrClosedSubmissionChange(
        bool wasClosed, bool isClosed, bool previousEnableSubmission, bool enableSubmission, int expectedRequests)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule
        {
            FacilityId = "facility-a",
            EndOfReportPeriodJobHasRun = wasClosed,
            EnableSubmission = previousEnableSubmission
        };
        dbContext.ReportSchedule.Add(schedule);
        await dbContext.SaveChangesAsync(cancellationToken);

        var manager = CreateScheduleManager(dbContext);
        var model = await manager.SingleAsync(row => row.Id == schedule.Id, cancellationToken);
        model.EndOfReportPeriodJobHasRun = isClosed;
        model.EnableSubmission = enableSubmission;
        await manager.UpdateAsync(model, cancellationToken);

        var requestIds = await dbContext.ReportScheduleStatusRefreshRequest
            .Select(row => row.ReportScheduleId).ToListAsync(cancellationToken);
        Assert.Equal(Enumerable.Repeat(schedule.Id, expectedRequests), requestIds);
    }

    [Theory]
    [InlineData(10_001, false, true)]
    [InlineData(40_000, false, false)]
    [InlineData(10_000, true, false)]
    public async Task RollupJob_BoundsQueueReadsAndCountsOnlyDistinctSchedules(
        int earlierRequests, bool distinctSchedules, bool expectTargetRefresh)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        // Queue rows for deleted schedules are valid and still have to be drained.
        var earlierScheduleId = Guid.NewGuid();
        await dbContext.Database.ExecuteSqlInterpolatedAsync($"""
            WITH RECURSIVE RequestNumbers(Number) AS (
                SELECT 1
                UNION ALL
                SELECT Number + 1 FROM RequestNumbers WHERE Number < {earlierRequests}
            )
            INSERT INTO ReportScheduleStatusRefreshRequest (ReportScheduleId)
            SELECT CASE WHEN {distinctSchedules} THEN printf('00000000-0000-0000-0000-%012x', Number)
                ELSE {earlierScheduleId} END
            FROM RequestNumbers;
            """, cancellationToken);

        var target = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = true, EndOfReportPeriodJobHasRun = true };
        dbContext.ReportEntry.Add(new ReportEntry
        {
            ReportSchedule = target,
            FacilityId = target.FacilityId,
            PatientId = "patient-a",
            PatientReportingStatus = PatientReportingStatus.Submitted
        });
        CreateScheduleManager(dbContext).RequestStatusRefresh(target.Id);
        await dbContext.SaveChangesAsync(cancellationToken);

        await RunRollupAsync(dbContext);

        var status = await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken);
        Assert.Equal(expectTargetRefresh ? ReportStatus.Completed : ReportStatus.Pending, status);
        var queuedSchedules = await dbContext.ReportScheduleStatusRefreshRequest.Select(row => row.ReportScheduleId).ToListAsync(cancellationToken);
        if (expectTargetRefresh)
        {
            Assert.Empty(queuedSchedules);
        }
        else
        {
            Assert.Equal(target.Id, Assert.Single(queuedSchedules));
            await RunRollupAsync(dbContext);
            Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        }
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
            ReportSchedule = new ReportSchedule
            {
                Id = scheduleId, FacilityId = "facility-a", EnableSubmission = true, EndOfReportPeriodJobHasRun = true
            }
        });
        var scheduleManager = CreateScheduleManager(dbContext);
        scheduleManager.RequestStatusRefresh();
        var requestCount = 1_001;
        scheduleManager.RequestStatusRefresh(Enumerable.Repeat(scheduleId, requestCount).ToArray());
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
        Assert.Equal(requestCount, await dbContext.ReportScheduleStatusRefreshRequest.CountAsync(cancellationToken));

        await dbContext.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_queue_delete", cancellationToken);
        await RunRollupAsync(dbContext);
        Assert.Equal(ReportStatus.Completed, await dbContext.ReportSchedule.Select(row => row.ReportStatus).SingleAsync(cancellationToken));
        Assert.Equal(scheduleId, await dbContext.ReportScheduleStatusRefreshRequest.Select(row => row.ReportScheduleId).SingleAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RollupJob_SkipsDeletedSchedulesAndRecalculatesAfterRestore(bool restoreByFacility)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        // A finished report whose stored status is out of date: with no failed patient left, the next
        // recalculation would make it Completed. Failure is a status that can be cleaned up and restored.
        var schedule = new ReportSchedule
        {
            FacilityId = "facility-a",
            Status = ScheduleStatus.Submitted,
            ReportStatus = ReportStatus.Failure,
            EnableSubmission = true,
            EndOfReportPeriodJobHasRun = true
        };
        dbContext.ReportSchedule.Add(schedule);
        var manager = CreateScheduleManager(dbContext);
        manager.RequestStatusRefresh(schedule.Id);
        await dbContext.SaveChangesAsync(cancellationToken);
        await manager.SoftDeleteByReportTrackingIdAsync(schedule.Id, cancellationToken);

        await RunRollupAsync(dbContext);

        Assert.Empty(await dbContext.ReportScheduleStatusRefreshRequest.ToListAsync(cancellationToken));
        var deletedSchedule = await manager.SingleAsync(row => row.Id == schedule.Id, cancellationToken);
        // Skipped: the status was not recalculated while the report was deleted.
        Assert.Equal(ReportStatus.Failure, deletedSchedule.ReportStatus);
        // LEGLINK-1236: a deleted report returns the status it had reached, which is what decides whether it
        // can be restored. Deleted is said by IsDeleted, not by swapping the status for Canceled.
        Assert.Equal(ReportStatus.Failure, deletedSchedule.ToApiModel().ReportStatus);
        // The facility-facing summary returns the same stored status and says deleted on its own field.
        var summary = await manager.GetReportSummary(schedule.Id.ToString(), cancellationToken);
        Assert.Equal(ReportStatus.Failure, summary!.ReportStatus);
        Assert.True(summary.IsDeleted);

        if (restoreByFacility)
            await manager.UpdateReportsDeletedStatusForFacility(schedule.FacilityId, false, cancellationToken);
        else
            await manager.RestoreByReportTrackingIdAsync(schedule.Id, cancellationToken);

        var request = Assert.Single(await dbContext.ReportScheduleStatusRefreshRequest.ToListAsync(cancellationToken));
        Assert.Equal(schedule.Id, request.ReportScheduleId);
        await RunRollupAsync(dbContext);
        var restoredSchedule = await manager.SingleAsync(row => row.Id == schedule.Id, cancellationToken);
        Assert.Equal(ReportStatus.Completed, restoredSchedule.ToApiModel().ReportStatus);
    }

    private static ReportScheduledManager CreateScheduleManager(ReportDbContext dbContext) =>
        new(dbContext, NullLogger<ReportScheduledManager>.Instance, Mock.Of<IQuartzJobHelper>(), Mock.Of<IReportPopulationManager>());

    private static Task RunRollupAsync(ReportDbContext dbContext) =>
        new ReportScheduleStatusRollupJob(dbContext, NullLogger<ReportScheduleStatusRollupJob>.Instance)
            .Execute(Mock.Of<IJobExecutionContext>());
}
