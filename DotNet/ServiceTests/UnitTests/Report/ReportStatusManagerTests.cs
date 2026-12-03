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
    [InlineData(null, false, null)]
    [InlineData(false, false, "{\"reportable\":false}")]
    [InlineData(null, true, "{\"validationResult\":{\"passed\":false,\"messageCount\":0}}")]
    [InlineData(true, true, "{\"reportable\":true,\"validationResult\":{\"passed\":false,\"messageCount\":0}}")]
    public async Task UpdateReportStatusAsync_StoresOnlyPresentAdditionalInfo(
        bool? reportable, bool includeValidation, string? expectedJson)
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a" };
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
            IsSuccess = true,
            CorrelationId = "correlation-a",
            Timestamp = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero),
            Reportable = reportable,
            ValidationResult = includeValidation ? new ValidationResult { Passed = false, MessageCount = 0 } : null
        }, cancellationToken);

        var storedJson = await dbContext.ReportEntryPatientStatusHistory
            .Select(history => history.AdditionalInfoJSON)
            .SingleAsync(cancellationToken);
        Assert.Equal(expectedJson, storedJson);

        var current = await dbContext.ReportEntry.SingleAsync(cancellationToken);
        Assert.Equal(includeValidation ? (bool?)false : null, current.ValidationPassed);
        Assert.Equal(includeValidation ? (long?)0 : null, current.ValidationMessageCount);
    }

    [Fact]
    public async Task UpdateReportStatusAsync_TracksStatusAndValidationInEventOrderIndependently()
    {
        var cancellationToken = CancellationToken.None;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(cancellationToken);
        var options = new DbContextOptionsBuilder<ReportDbContext>().UseSqlite(connection).Options;
        await using var dbContext = new ReportDbContext(options);
        await dbContext.Database.EnsureCreatedAsync(cancellationToken);

        var schedule = new ReportSchedule { FacilityId = "facility-a" };
        var entry = new ReportEntry { FacilityId = schedule.FacilityId, PatientId = "patient-a", ReportSchedule = schedule };
        dbContext.ReportEntry.Add(entry);
        await dbContext.SaveChangesAsync(cancellationToken);
        dbContext.ChangeTracker.Clear();

        var manager = new ReportStatusManager(dbContext);
        var newest = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(-5));
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Submission, newest), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-1),
            new ValidationResult { Passed = false, MessageCount = 0 }), cancellationToken);
        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(-2),
            new ValidationResult { Passed = true, MessageCount = 10 }), cancellationToken);
        var afterLateValidation = await dbContext.ReportEntry.AsNoTracking().SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submitted, afterLateValidation.PatientReportingStatus);
        Assert.Equal(newest.UtcDateTime, afterLateValidation.PatientReportingStatusUpdatedOn);

        await manager.UpdateReportStatusAsync(CreateUpdate(PatientReportingStatus.Validation, newest.AddMinutes(1)), cancellationToken);

        var current = await dbContext.ReportEntry.SingleAsync(cancellationToken);
        Assert.Equal(PatientReportingStatus.Submission, current.PatientReportingStatus);
        Assert.Equal(newest.AddMinutes(1).UtcDateTime, current.PatientReportingStatusUpdatedOn);
        Assert.False(current.ValidationPassed);
        Assert.Equal(0L, current.ValidationMessageCount);
        Assert.Equal(newest.AddMinutes(-1).UtcDateTime, current.ValidationResultUpdatedOn);

        var history = await dbContext.ReportEntryPatientStatusHistory.ToListAsync(cancellationToken);
        Assert.Equal(4, history.Count);
        Assert.All(history, item => Assert.Equal(entry.Id, item.ReportEntryId));
        Assert.Contains(history, item => item.Status == PatientReportingStatus.Validation &&
            item.OccurredAt == newest.AddMinutes(-2).UtcDateTime);

        ReportStatusUpdatedValue CreateUpdate(PatientReportingStatus status, DateTimeOffset timestamp,
            ValidationResult? validationResult = null) => new()
        {
            ReportScheduleId = schedule.Id.ToString(),
            PatientId = entry.PatientId,
            Status = status,
            IsSuccess = true,
            CorrelationId = "correlation-a",
            Timestamp = timestamp,
            ValidationResult = validationResult
        };
    }
}
