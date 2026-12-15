using System.Data.Common;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class ReportEntryCreationRaceTests
{
    [Fact]
    public async Task GetOrCreateAsync_WhenAnotherWriterWins_ReturnsTheExistingEntry()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"report-entry-race-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={databasePath};Pooling=False";
        var baseOptions = new DbContextOptionsBuilder<ReportDbContext>()
            .UseSqlite(connectionString)
            .Options;
        var scheduleId = Guid.NewGuid();
        const string facilityId = "facility-race";
        const string patientId = "patient-race";
        var winningEntryId = Guid.NewGuid();

        try
        {
            await using (var setupContext = new ReportDbContext(baseOptions))
            {
                await setupContext.Database.EnsureCreatedAsync();
                setupContext.ReportSchedule.Add(new ReportSchedule
                {
                    Id = scheduleId,
                    FacilityId = facilityId,
                    CreateDate = DateTime.UtcNow,
                    ReportStartDate = DateTimeOffset.UtcNow.AddDays(-1),
                    ReportEndDate = DateTimeOffset.UtcNow.AddDays(1),
                    EnableSubmission = true,
                    Frequency = Frequency.Monthly,
                    Status = ScheduleStatus.Scheduled
                });
                await setupContext.SaveChangesAsync();
            }

            var raceInterceptor = new SchedulePatientInsertRaceInterceptor(
                baseOptions, scheduleId, winningEntryId, facilityId, patientId);
            var raceOptions = new DbContextOptionsBuilder<ReportDbContext>()
                .UseSqlite(connectionString)
                .AddInterceptors(raceInterceptor)
                .Options;

            await using (var context = new ReportDbContext(raceOptions))
            {
                var manager = new ReportEntryManager(
                    context,
                    Mock.Of<IReportServiceMetrics>(),
                    NullLogger<ReportEntryManager>.Instance,
                    Mock.Of<IReportScheduledManager>());

                raceInterceptor.Arm();
                var result = await manager.GetOrCreateAsync(new ReportEntryModel
                {
                    FacilityId = facilityId,
                    PatientId = patientId,
                    ReportScheduleId = scheduleId,
                    ReportingStatus = ReportingStatus.PatientIdentified
                }, CancellationToken.None);

                Assert.Equal(winningEntryId, result.Id);
            }

            await using (var verificationContext = new ReportDbContext(baseOptions))
            {
                Assert.Equal(1, await verificationContext.ReportEntry
                    .CountAsync(entry => entry.ReportScheduleId == scheduleId && entry.PatientId == patientId));
            }
        }
        finally
        {
            if (File.Exists(databasePath))
            {
                File.Delete(databasePath);
            }
        }
    }

    private sealed class SchedulePatientInsertRaceInterceptor(
        DbContextOptions<ReportDbContext> competingWriterOptions,
        Guid scheduleId,
        Guid entryId,
        string facilityId,
        string patientId) : DbTransactionInterceptor
    {
        private int _armed;

        public void Arm() => Volatile.Write(ref _armed, 1);

        public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection,
            TransactionStartingEventData eventData,
            InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                await using var competingContext = new ReportDbContext(competingWriterOptions);
                competingContext.ReportEntry.Add(new ReportEntry
                {
                    Id = entryId,
                    FacilityId = facilityId,
                    PatientId = patientId,
                    ReportScheduleId = scheduleId,
                    ReportingStatus = ReportingStatus.PatientIdentified,
                    CreateDate = DateTime.UtcNow
                });
                await competingContext.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }
}
