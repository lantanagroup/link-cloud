using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Enums;
using Microsoft.Extensions.DependencyInjection;
using PatientReportingStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.PatientReportingStatus;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// Covers what the Admin UI reads about failed patients (LEGLINK-1236) on real SQL Server: the number of
/// failed patients on each row of the report search, and the patient search filtered and sorted by the
/// patient's reporting status.
/// </summary>
/// <remarks>
/// The same behavior is covered on the SQLite fixture in ReportScheduledManagerTests and
/// ReportEntryManagerTests. These run on SQL Server because that is where the queries run in every
/// environment: the count is a subquery inside a sorted and paged search, the status is stored as text, and
/// the report search sorts by dates with an offset, which SQLite cannot do. The fixture's database is shared
/// by the whole collection, so each test works in a facility of its own.
/// </remarks>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public class PatientReportingStatusSearchSqlServerTests
{
    private const string FailedPatientError = "Submission failed.";

    private readonly IServiceScopeFactory _scopeFactory;

    public PatientReportingStatusSearchSqlServerTests(ReportSqlServerIntegrationTestFixture fixture)
    {
        _scopeFactory = fixture.ScopeFactory;
    }

    [Theory]
    [InlineData("reportEndDate")]
    [InlineData("stuckSince")]
    [InlineData("status")]
    [InlineData(null)]
    public async Task ReportSearch_SortedAndPaged_CountsTheFailedPatientsOfTheRowItReturns(string? sortBy)
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var earlier = CreateReport(facilityId, ScheduleStatus.EndOfPeriod, new DateTimeOffset(2026, 3, 31, 0, 0, 0, TimeSpan.Zero));
        var later = CreateReport(facilityId, ScheduleStatus.Scheduled, new DateTimeOffset(2026, 4, 30, 0, 0, 0, TimeSpan.Zero));
        context.ReportSchedule.AddRange(earlier, later);
        await context.SaveChangesAsync();

        // A patient with no status is one from before the status existed. It is not a failed patient.
        await SeedPatientsAsync(context, earlier, PatientReportingStatus.Submitted, PatientReportingStatus.Failed);
        await SeedPatientsAsync(context, later,
            PatientReportingStatus.Failed, PatientReportingStatus.Failed, PatientReportingStatus.Failed,
            PatientReportingStatus.Validation, null);

        // "later" is last by every sort here: it ends later, was created later, and Scheduled follows
        // EndOfPeriod by name. Descending, it is the one row of the first page.
        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: sortBy, sortOrder: SortOrder.Descending, pageSize: 1, pageNumber: 1);

        var record = Assert.Single(page.Records);
        Assert.Equal(later.Id, record.Id);
        Assert.Equal(3, record.FailedPatientCount);
        Assert.Equal(2, page.Metadata.TotalCount);

        var nextPage = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: sortBy, sortOrder: SortOrder.Descending, pageSize: 1, pageNumber: 2);

        Assert.Equal(1, Assert.Single(nextPage.Records).FailedPatientCount);
    }

    [Fact]
    public async Task ReportSearch_ReportWithoutFailedPatients_CountsZero()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportScheduledManager>();

        var facilityId = Guid.NewGuid().ToString();
        var withPatients = CreateReport(facilityId, ScheduleStatus.EndOfPeriod, DateTimeOffset.UtcNow);
        var withoutPatients = CreateReport(facilityId, ScheduleStatus.Scheduled, DateTimeOffset.UtcNow);
        context.ReportSchedule.AddRange(withPatients, withoutPatients);
        await context.SaveChangesAsync();
        await SeedPatientsAsync(context, withPatients, PatientReportingStatus.Submitted, PatientReportingStatus.NotReportable, null);

        var page = await sut.SearchAsync(facilityId, null, null, null, null, null, null,
            includeDeleted: false, sortBy: null, sortOrder: null, pageSize: 10, pageNumber: 1);

        Assert.Equal(2, page.Records.Count);
        Assert.All(page.Records, r => Assert.Equal(0, r.FailedPatientCount));
    }

    [Fact]
    public async Task PatientSearch_FiltersAndSortsByThePatientReportingStatus()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var sut = scope.ServiceProvider.GetRequiredService<IReportEntryManager>();

        var report = CreateReport(Guid.NewGuid().ToString(), ScheduleStatus.EndOfPeriod, DateTimeOffset.UtcNow);
        context.ReportSchedule.Add(report);
        await context.SaveChangesAsync();
        await SeedPatientsAsync(context, report,
            PatientReportingStatus.Failed, PatientReportingStatus.Submitted,
            PatientReportingStatus.InitialAcquisition, PatientReportingStatus.Failed, null);

        var failed = await SearchPatientsAsync(sut, report.Id, sortBy: null, PatientReportingStatus.Failed);
        Assert.Equal(2, failed.Count);
        Assert.All(failed, r => Assert.Equal(PatientReportingStatus.Failed, r.PatientReportingStatus));
        Assert.All(failed, r => Assert.Equal(FailedPatientError, r.ErrorMessage));

        // The status is stored as text, so it sorts by name. The patient without a status matches no value.
        var sorted = await SearchPatientsAsync(sut, report.Id, sortBy: "patientReportingStatus",
            PatientReportingStatus.Submitted, PatientReportingStatus.InitialAcquisition, PatientReportingStatus.Failed);
        Assert.Equal(
            new PatientReportingStatus?[]
            {
                PatientReportingStatus.Failed, PatientReportingStatus.Failed,
                PatientReportingStatus.InitialAcquisition, PatientReportingStatus.Submitted
            },
            sorted.Select(r => r.PatientReportingStatus));
        Assert.All(sorted.Where(r => r.PatientReportingStatus != PatientReportingStatus.Failed),
            r => Assert.Null(r.ErrorMessage));

        var all = await SearchPatientsAsync(sut, report.Id, sortBy: null);
        Assert.Equal(5, all.Count);
    }

    private static async Task<List<LantanaGroup.Link.Report.Models.ReportEntryModel>> SearchPatientsAsync(
        IReportEntryManager sut,
        Guid reportScheduleId,
        string? sortBy,
        params PatientReportingStatus[] patientReportingStatuses)
    {
        var result = await sut.SearchAsync(
            facilityId: null,
            patientId: null,
            reportScheduleId: reportScheduleId,
            reportingStatuses: null,
            submissionStatuses: null,
            submissionStatusIsNull: false,
            reportType: null,
            sortBy: sortBy,
            sortOrder: SortOrder.Ascending,
            pageSize: 10,
            pageNumber: 1,
            cancellationToken: default,
            patientReportingStatuses: patientReportingStatuses.ToList());

        return result.Records;
    }

    private static ReportSchedule CreateReport(string facilityId, ScheduleStatus status, DateTimeOffset periodEnd)
    {
        return new ReportSchedule
        {
            Id = Guid.NewGuid(),
            FacilityId = facilityId,
            Status = status,
            IsDeleted = false,
            ReportStartDate = periodEnd.AddDays(-30),
            ReportEndDate = periodEnd,
            // Created when its period ends, so the report that ends later was also created later.
            CreateDate = periodEnd.UtcDateTime,
            ModifyDate = null
        };
    }

    /// <summary>
    /// Adds one patient to the report for each status given. Null is a patient with no status. A failed
    /// patient gets an error message, as the status update that fails a patient stores one.
    /// </summary>
    private static async Task SeedPatientsAsync(ReportDbContext context,
                                                ReportSchedule report,
                                                params PatientReportingStatus?[] statuses)
    {
        foreach (var status in statuses)
        {
            context.ReportEntry.Add(new ReportEntry
            {
                Id = Guid.NewGuid(),
                FacilityId = report.FacilityId,
                ReportScheduleId = report.Id,
                PatientId = Guid.NewGuid().ToString(),
                CreateDate = DateTime.UtcNow,
                ReportingStatus = ReportingStatus.PatientIdentified,
                PatientReportingStatus = status,
                ErrorMessage = status == PatientReportingStatus.Failed ? FailedPatientError : null
            });
        }

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
    }
}
