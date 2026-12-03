using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums.Reporting;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class ReportStatusManagerTests
{
    [Theory]
    [InlineData(true, true, true, PatientReportingStatus.Submission)]
    [InlineData(false, true, true, PatientReportingStatus.NotSubmitted)]
    [InlineData(true, false, false, PatientReportingStatus.Failed)]
    [InlineData(false, false, false, PatientReportingStatus.Failed)]
    public async Task UpdateReportStatusAsync_UsesScheduleSettingAfterSuccessfulValidation(
        bool enableSubmission, bool isSuccess, bool includeValidation, PatientReportingStatus expectedStatus)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a", EnableSubmission = enableSubmission };
        var entry = new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule };
        dbContext.ReportEntry.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var manager = new ReportStatusManager(dbContext);
        await manager.UpdateReportStatusAsync(new ReportStatusUpdatedValue
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = PatientReportingStatus.Validation,
            IsSuccess = isSuccess,
            CorrelationId = "correlation-a",
            Timestamp = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
            ValidationResult = includeValidation ? new ValidationResult { Passed = false, MessageCount = 0 } : null
        }, cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(cancellationToken);
        Assert.Equal(expectedStatus, current.PatientReportingStatus);
        Assert.Equal(includeValidation ? (bool?)false : null, current.ValidationPassed);
        Assert.Equal(includeValidation ? (long?)0 : null, current.ValidationMessageCount);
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
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Submission, newest.AddMinutes(-2)), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-1),
            new ValidationResult { Passed = false, MessageCount = 0 }), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-2),
            new ValidationResult { Passed = true, MessageCount = 10 }), cancellationToken);
        var afterLateValidation = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submitted, afterLateValidation.PatientReportingStatus);
        Assert.Equal(newest.AddMinutes(-2).UtcDateTime, afterLateValidation.PatientReportingStatusUpdatedOn);

        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(1)), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Submission, newest.AddMinutes(2),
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
}
