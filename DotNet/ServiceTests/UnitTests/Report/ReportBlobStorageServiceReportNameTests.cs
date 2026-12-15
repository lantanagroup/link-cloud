using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using Microsoft.Extensions.Options;

namespace UnitTests.Report;

[Trait("Category", "UnitTests")]
public class ReportBlobStorageServiceReportNameTests
{
    private const string FacilityId = "17150-hfhs";

    [Theory]
    [InlineData(null)]
    [InlineData("internal-root")]
    [InlineData("internal/nested/root")]
    public void GetReportName_PersistedUri_ReturnsTheNameItWasCreatedWith(string? blobRoot)
    {
        var service = CreateService(blobRoot);
        var schedule = CreateSchedule();
        var createdName = service.CreateReportName(schedule, "17150");
        schedule.PayloadRootUri = service.GetUri(createdName)!.ToString();

        var reportName = service.GetReportName(schedule);

        Assert.Equal(createdName, reportName);
        Assert.StartsWith("17150_", reportName);
    }

    [Fact]
    public void GetReportName_PersistedUnderTheFacilityId_KeepsTheFacilityIdAfterTheOrgIdIsSet()
    {
        var service = CreateService("root");
        var schedule = CreateSchedule();
        schedule.PayloadRootUri = service.GetUri(service.CreateReportName(schedule, FacilityId))!.ToString();

        var reportName = service.GetReportName(schedule);

        Assert.StartsWith($"{FacilityId}_", reportName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a uri")]
    public void GetReportName_NoUsablePersistedUri_FallsBackToTheFacilityId(string? payloadRootUri)
    {
        var service = CreateService("root");
        var schedule = CreateSchedule();
        schedule.PayloadRootUri = payloadRootUri;

        var reportName = service.GetReportName(schedule);

        Assert.StartsWith($"{FacilityId}_", reportName);
        Assert.EndsWith(schedule.Id.ToString(), reportName);
    }

    [Fact]
    public void CreateReportName_UsesTheGivenOrgIdAndTheScheduleId()
    {
        var service = CreateService(null);
        var schedule = CreateSchedule();

        var reportName = service.CreateReportName(schedule, "01234");

        Assert.StartsWith("01234_", reportName);
        Assert.EndsWith(schedule.Id.ToString(), reportName);
    }

    private static BlobStorageService CreateService(string? blobRoot)
    {
        return new BlobStorageService(Options.Create(new BlobStorageSettings
        {
            ConnectionString = "UseDevelopmentStorage=true",
            BlobContainerName = "internal",
            BlobRoot = blobRoot
        }));
    }

    private static ReportScheduleModel CreateSchedule()
    {
        return new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = FacilityId,
            ReportTypes = ["NHSNdQMAcuteCareHospitalInitialPopulation", "NHSNGlycemicControlHypoglycemicInitialPopulation"],
            ReportStartDate = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            ReportEndDate = new DateTimeOffset(2026, 11, 30, 23, 59, 59, TimeSpan.Zero)
        };
    }
}
