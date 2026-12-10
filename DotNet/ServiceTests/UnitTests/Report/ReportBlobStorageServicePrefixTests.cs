using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using Microsoft.Extensions.Options;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers which folder a retention cleanup may delete from, and what it refuses.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportBlobStorageServicePrefixTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("internal-root")]
    [InlineData("internal/nested/root")]
    public void ResolveReportPrefix_RecordedFolder_ReturnsItWithATrailingSlash(string? blobRoot)
    {
        var service = CreateService(blobRoot);
        var schedule = CreateSchedule();
        var name = service.CreateReportName(schedule, "17150");
        schedule.PayloadRootUri = service.GetUri(name)!.ToString();

        var prefix = service.ResolveReportPrefix(schedule);

        Assert.Equal(blobRoot is null ? $"{name}/" : $"{blobRoot}/{name}/", prefix);
    }

    [Fact]
    public void ResolveReportPrefix_NoRecordedFolder_UsesTheNameReportWritesUnder()
    {
        var service = CreateService("root");
        var schedule = CreateSchedule();

        var prefix = service.ResolveReportPrefix(schedule);

        Assert.Equal($"root/{service.GetReportName(schedule)}/", prefix);
        Assert.EndsWith($"{schedule.Id}/", prefix);
    }

    [Theory]
    [InlineData("https://internalacct.blob.core.windows.net/external/root/{0}", "not in the internal container")]
    [InlineData("https://otheracct.blob.core.windows.net/internal/root/{0}", "not in the internal container")]
    [InlineData("https://internalacct.blob.core.windows.net/internal/old-root/{0}", "configured blob root")]
    [InlineData("https://internalacct.blob.core.windows.net/internal/{0}", "configured blob root")]
    [InlineData("not a uri", "not a valid URI")]
    public void ResolveReportPrefix_RecordedSomewhereElse_Refuses(string payloadRootUri, string reason)
    {
        var schedule = CreateSchedule();
        schedule.PayloadRootUri = string.Format(payloadRootUri, $"17150_ach_20260101_{schedule.Id}");

        var exception = Assert.Throws<ReportScrubException>(
            () => CreateService("root").ResolveReportPrefix(schedule));

        Assert.Contains(reason, exception.Message);
        Assert.Equal(0, exception.RecordsDeleted);
    }

    [Theory]
    [InlineData("17150_ach_20260101")]
    [InlineData("17150_ach_20260101_00000000-0000-0000-0000-000000000001")]
    public void ResolveReportPrefix_FolderWithoutTheReportsId_Refuses(string folder)
    {
        var schedule = CreateSchedule();
        schedule.PayloadRootUri = $"https://internalacct.blob.core.windows.net/internal/root/{folder}";

        var exception = Assert.Throws<ReportScrubException>(
            () => CreateService("root").ResolveReportPrefix(schedule));

        Assert.Contains("does not end in the report's id", exception.Message);
    }

    [Fact]
    public void ResolveReportPrefix_StorageNotConfigured_Refuses()
    {
        var service = new BlobStorageService(Options.Create(new BlobStorageSettings()));

        Assert.Throws<ReportScrubException>(() => service.ResolveReportPrefix(CreateSchedule()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("folder")]
    public async Task DeleteByPrefixAsync_PrefixThatIsNotOneFolder_Throws(string prefix)
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => CreateService(null).DeleteByPrefixAsync(prefix, 1, CancellationToken.None));
    }

    private static ReportScheduleModel CreateSchedule()
    {
        return new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = "17150-hfhs",
            ReportTypes = ["NHSNAcuteCareHospitalMonthlyInitialPopulation"],
            ReportStartDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };
    }

    private static BlobStorageService CreateService(string? blobRoot)
    {
        return new BlobStorageService(Options.Create(new BlobStorageSettings
        {
            ConnectionString = "BlobEndpoint=https://internalacct.blob.core.windows.net/;SharedAccessSignature=sig=x",
            BlobContainerName = "internal",
            BlobRoot = blobRoot
        }));
    }
}
