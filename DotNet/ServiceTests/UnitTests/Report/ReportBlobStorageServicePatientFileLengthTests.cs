using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using Microsoft.Extensions.Options;
using System.Runtime.CompilerServices;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// The listing seam feeds pages. No storage client is called.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportBlobStorageServicePatientFileLengthTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("internal/nested/root")]
    public async Task GetPatientFileLengthsAsync_ListsEveryPage_MapsLengthsAndOmitsAMissingPatient(string? blobRoot)
    {
        using var cancellation = new CancellationTokenSource();
        var service = new PagedBlobStorage(blobRoot);
        var schedule = CreateSchedule();
        var reportName = service.GetReportName(schedule);
        var uploaded = service.GetBlobName(reportName, "patient-a.ndjson");
        var prefix = uploaded[..uploaded.LastIndexOf('/')] + "/";
        var sibling = prefix.TrimEnd('/') + "x/patient-a.ndjson";

        service.Pages =
        [
            [
                (prefix + "patient-a.ndjson", 10L),
                (prefix + "manifest.ndjson", 999L),
                (sibling, 77L)
            ],
            [
                (prefix + "patient-b.ndjson", 20L),
                (prefix + "nested/patient-b.ndjson", 50L)
            ]
        ];

        var lengths = await service.GetPatientFileLengthsAsync(
            schedule,
            ["b", "a", " ", "c"],
            cancellation.Token);

        Assert.Equal(prefix, service.ListedPrefix);
        Assert.Equal(cancellation.Token, service.ListedToken);
        Assert.Equal(2, service.PagesYielded);
        Assert.Equal(
            [new PatientFileLength("patient-a.ndjson", 10), new PatientFileLength("patient-b.ndjson", 20)],
            lengths);
    }

    [Fact]
    public async Task GetPatientFileLengthsAsync_CancelledBeforeTheNextPage_Stops()
    {
        using var cancellation = new CancellationTokenSource();
        var service = new PagedBlobStorage("root")
        {
            CancelAfterPage = () => cancellation.Cancel()
        };
        var schedule = CreateSchedule();
        var reportName = service.GetReportName(schedule);
        var uploaded = service.GetBlobName(reportName, "patient-a.ndjson");
        var prefix = uploaded[..uploaded.LastIndexOf('/')] + "/";
        service.Pages =
        [
            [(prefix + "patient-a.ndjson", 10L)],
            [(prefix + "patient-b.ndjson", 20L)]
        ];

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.GetPatientFileLengthsAsync(schedule, ["a", "b"], cancellation.Token));

        Assert.Equal(1, service.PagesYielded);
        Assert.Equal(cancellation.Token, service.ListedToken);
    }

    [Fact]
    public async Task GetPatientFileLengthsAsync_ListedPatientFileWithoutLength_Throws()
    {
        var service = new PagedBlobStorage(null);
        var schedule = CreateSchedule();
        var reportName = service.GetReportName(schedule);
        var uploaded = service.GetBlobName(reportName, "patient-a.ndjson");
        var prefix = uploaded[..uploaded.LastIndexOf('/')] + "/";
        service.Pages =
        [
            [(prefix + "patient-a.ndjson", null)]
        ];

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.GetPatientFileLengthsAsync(schedule, ["a"], CancellationToken.None));

        Assert.Contains("patient-a.ndjson", ex.Message);
    }

    private static ReportScheduleModel CreateSchedule()
    {
        return new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = "facility-a",
            ReportTypes = ["measure-a"],
            ReportStartDate = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            ReportEndDate = new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero)
        };
    }

    private sealed class PagedBlobStorage : BlobStorageService
    {
        public List<List<(string Name, long? Length)>> Pages { get; set; } = [];
        public string? ListedPrefix { get; private set; }
        public CancellationToken ListedToken { get; private set; }
        public int PagesYielded { get; private set; }
        public Action? CancelAfterPage { get; set; }

        public PagedBlobStorage(string? blobRoot)
            : base(Options.Create(new BlobStorageSettings
            {
                ConnectionString = "UseDevelopmentStorage=true",
                BlobContainerName = "internal",
                BlobRoot = blobRoot
            }))
        {
        }

        protected override async IAsyncEnumerable<IReadOnlyList<ListedReportBlob>> ListReportFolderPages(
            string prefix,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            ListedPrefix = prefix;
            ListedToken = cancellationToken;
            foreach (var page in Pages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                PagesYielded++;
                yield return page.Select(item => new ListedReportBlob(item.Name, item.Length)).ToList();
                CancelAfterPage?.Invoke();
            }
        }
    }
}
