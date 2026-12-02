using LantanaGroup.Link.Report.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// Proves the NHSN org id migration fills the column for schedules that already exist, against SQL Server
/// LocalDB. The test skips when MSSQLLocalDB is not installed (CI agents).
/// </summary>
[Collection("ReportPopulationLocalDb")]
public sealed class ReportScheduleNhsnOrgIdMigrationTests
{
    private const string PreviousMigration = "20261113194508_AddQuartzMisfireOrigFireTime";

    [LocalDbFact]
    public async Task Migration_ExistingSchedule_StoresItsFacilityIdAsTheOrgId()
    {
        await using var database = await LocalDbReportDatabase.CreateUnmigratedAsync();
        var scheduleId = Guid.NewGuid();

        await using (var scope = database.Provider.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
            await MigrateToAsync(context, PreviousMigration);
            await SeedScheduleAsync(context, scheduleId, "17150-hfhs");

            await MigrateToAsync(context, null);
        }

        await using var readScope = database.Provider.CreateAsyncScope();
        var read = readScope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var schedule = await read.ReportSchedule.AsNoTracking().SingleAsync(s => s.Id == scheduleId);

        Assert.Equal("17150-hfhs", schedule.NhsnOrgId);
    }

    private static Task MigrateToAsync(ReportDbContext context, string? targetMigration)
    {
        var migrator = context.Database.GetService<IMigrator>()
            ?? throw new InvalidOperationException("Report migrations are not available.");
        return migrator.MigrateAsync(targetMigration);
    }

    // Seeded with SQL naming only the older schema's columns; the current entity writes the new one.
    private static Task<int> SeedScheduleAsync(ReportDbContext context, Guid id, string facilityId)
    {
        var start = DateTimeOffset.UtcNow.AddDays(-7);
        var end = DateTimeOffset.UtcNow.AddDays(7);

        return context.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO [ReportSchedule]
                ([Id], [FacilityId], [CreateDate], [ReportStartDate], [ReportEndDate], [EnableSubmission],
                 [EndOfReportPeriodJobHasRun], [Frequency], [Status])
            VALUES
                ({id}, {facilityId}, {DateTime.UtcNow}, {start}, {end}, {true}, {false}, {"Discharge"}, {"New"})");
    }
}
