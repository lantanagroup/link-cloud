using System.Data.Common;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Task = System.Threading.Tasks.Task;

namespace IntegrationTests.Report.Managers;

/// <summary>
/// Deletes reports' files from real blob storage, with the reports in real SQL Server: which files go, which
/// stay, and that the database is left exactly as it was.
/// </summary>
[Collection("IntegrationTests")]
[Trait("Category", "IntegrationTests")]
public sealed class ReportRetentionScrubberTests : IAsyncLifetime
{
    private const string BlobRoot = "scrub-root";
    private const string ReportType = "NHSNAcuteCareHospitalMonthlyInitialPopulation";

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly string _connectionString;
    private readonly string _facilityId = $"scrub-{Guid.NewGuid():N}";
    private readonly BlobContainerClient _internal;
    private readonly BlobContainerClient _external;

    public ReportRetentionScrubberTests(ReportSqlServerIntegrationTestFixture sql, ReportIntegrationTestFixture azurite)
    {
        _scopeFactory = sql.ScopeFactory;
        _connectionString = azurite.AzuriteConnectionString;
        _internal = new BlobContainerClient(_connectionString, $"internal-{Guid.NewGuid():N}");
        _external = new BlobContainerClient(_connectionString, $"external-{Guid.NewGuid():N}");
    }

    public async Task InitializeAsync()
    {
        await _internal.CreateAsync();
        await _external.CreateAsync();
    }

    public async Task DisposeAsync()
    {
        await _internal.DeleteIfExistsAsync();
        await _external.DeleteIfExistsAsync();
    }

    [Fact]
    public async Task ScrubAsync_OneOfTwoReports_DeletesAllOfItsFilesAndNoneOfTheOthers()
    {
        var first = await SeedReportAsync();
        var second = await SeedReportAsync();
        var firstFiles = await UploadFilesAsync(_internal, first);
        var secondFiles = await UploadFilesAsync(_internal, second);
        // Starts with the first report's folder name, so a prefix without its trailing slash would match it.
        var neighbor = $"{FolderOf(first)}0/patient-9.ndjson";
        await UploadAsync(_internal, neighbor);

        var deleted = await ScrubAsync(first.Id);

        Assert.Equal(firstFiles.Count, deleted);
        Assert.Equal(secondFiles.Append(neighbor).Order(), await ListAsync(_internal));
    }

    [Fact]
    public async Task ScrubAsync_SameFolderInTheExternalContainer_LeavesItAsItWas()
    {
        var report = await SeedReportAsync();
        await UploadFilesAsync(_internal, report);
        var submitted = await UploadFilesAsync(_external, report);
        var before = await ReadAllAsync(_external);

        await ScrubAsync(report.Id);

        Assert.Empty(await ListAsync(_internal));
        Assert.Equal(submitted.Order(), await ListAsync(_external));
        Assert.Equal(before, await ReadAllAsync(_external));
    }

    [Fact]
    public async Task ScrubAsync_PayloadRootInTheExternalContainer_IsRefusedAndDeletesNothing()
    {
        var report = await SeedReportAsync(uri => uri.Replace(_internal.Name, _external.Name));
        var submitted = await UploadFilesAsync(_external, report);
        var stored = await UploadFilesAsync(_internal, report);

        var exception = await Assert.ThrowsAsync<ReportScrubException>(() => ScrubAsync(report.Id));

        Assert.Equal("The report's payload root is not in the internal container", exception.Message);
        Assert.Equal(submitted.Order(), await ListAsync(_external));
        Assert.Equal(stored.Order(), await ListAsync(_internal));
    }

    [Theory]
    [InlineData(ReportRetentionStatus.PendingDeletion)]
    [InlineData(ReportRetentionStatus.Scrubbed)]
    public async Task ScrubAsync_RunTwice_DeletesNothingTheSecondTime(ReportRetentionStatus status)
    {
        var report = await SeedReportAsync(status: status);
        var files = await UploadFilesAsync(_internal, report);

        Assert.Equal(files.Count, await ScrubAsync(report.Id));
        Assert.Equal(0, await ScrubAsync(report.Id));
    }

    [Theory]
    [InlineData(RetentionMode.Scrub)]
    [InlineData(RetentionMode.Purge)]
    public async Task ScrubAsync_SoftDeletedReport_IsCleanedUpInEitherMode(RetentionMode mode)
    {
        var report = await SeedReportAsync(isDeleted: true);
        var files = await UploadFilesAsync(_internal, report);

        Assert.Equal(files.Count, await ScrubAsync(report.Id, mode));
        Assert.Empty(await ListAsync(_internal));
    }

    [Fact]
    public async Task ScrubAsync_MoreFilesThanOneListingPage_DeletesThemAll()
    {
        var report = await SeedReportAsync();
        // Storage lists at most 5000 at a time.
        await Parallel.ForEachAsync(Enumerable.Range(0, 5100),
                                    new ParallelOptions { MaxDegreeOfParallelism = 32 },
                                    async (i, _) => await UploadAsync(_internal, $"{FolderOf(report)}/patient-{i}.ndjson"));

        Assert.Equal(5100, await ScrubAsync(report.Id));
        Assert.Empty(await ListAsync(_internal));
    }

    [Fact]
    public async Task ScrubAsync_FileThatCannotBeDeleted_ReportsHowManyWereDeleted()
    {
        var report = await SeedReportAsync();
        var files = await UploadFilesAsync(_internal, report);
        // Storage refuses to delete a leased file.
        await _internal.GetBlobClient(files[0]).GetBlobLeaseClient().AcquireAsync(TimeSpan.FromSeconds(60));

        var exception = await Assert.ThrowsAsync<ReportScrubException>(() => ScrubAsync(report.Id));

        var remaining = await ListAsync(_internal);
        Assert.Contains(files[0], remaining);
        Assert.Equal(files.Count - remaining.Count, exception.RecordsDeleted);
        Assert.False(RetentionParticipantRules.IsRequestWide(exception));
        await _internal.GetBlobClient(files[0]).GetBlobLeaseClient().BreakAsync(TimeSpan.Zero);
    }

    [Fact]
    public async Task ScrubAsync_StorageUnreachable_FailsTheWholeRequest()
    {
        // Nothing listens on port 1, so this is what the storage client really throws in an outage.
        var settings = new BlobStorageSettings
        {
            ConnectionString = "DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=a2V5;" +
                               "BlobEndpoint=http://127.0.0.1:1/devstoreaccount1;",
            BlobContainerName = "internal"
        };
        var report = await SeedReportAsync(_ => null);

        var exception = await Assert.ThrowsAsync<ReportScrubException>(() => ScrubAsync(report.Id, settings: settings));

        Assert.True(RetentionParticipantRules.IsRequestWide(exception));
    }

    [Fact]
    public async Task ScrubAsync_ReportNotInACleanup_IsRefusedAndDeletesNothing()
    {
        var report = await SeedReportAsync(status: ReportRetentionStatus.None);
        var files = await UploadFilesAsync(_internal, report);

        var exception = await Assert.ThrowsAsync<ReportScrubException>(() => ScrubAsync(report.Id));

        Assert.Equal("The report is not pending deletion", exception.Message);
        Assert.Equal(files.Order(), await ListAsync(_internal));
    }

    [Fact]
    public async Task ScrubAsync_ReportOfAnotherFacility_IsRefusedAndDeletesNothing()
    {
        var report = await SeedReportAsync();
        var files = await UploadFilesAsync(_internal, report);

        await Assert.ThrowsAsync<ReportScrubException>(() => ScrubAsync(report.Id, facilityId: "another-facility"));

        Assert.Equal(files.Order(), await ListAsync(_internal));
    }

    [Fact]
    public async Task ScrubAsync_ReportThatDoesNotExist_DeletesNothing()
    {
        Assert.Equal(0, await ScrubAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ScrubAsync_Always_LeavesEveryReportTableAsItWas()
    {
        var first = await SeedReportAsync();
        await SeedReportAsync();
        await UploadFilesAsync(_internal, first);
        var before = await SnapshotDatabaseAsync();
        Assert.Contains(before, row => row.StartsWith("ReportResource") && row.Contains(first.Id.ToString()));
        Assert.Contains(before, row => row.StartsWith("EntryMeasureReport") && row.Contains("patient-1-ach.mr"));

        Assert.NotEqual(0, await ScrubAsync(first.Id));

        Assert.Equal(before, await SnapshotDatabaseAsync());
    }

    private async Task<long> ScrubAsync(Guid reportScheduleId,
                                        RetentionMode mode = RetentionMode.Scrub,
                                        string? facilityId = null,
                                        BlobStorageSettings? settings = null)
    {
        using var scope = _scopeFactory.CreateScope();
        var scrubber = new ReportRetentionScrubber(
            scope.ServiceProvider.GetRequiredService<ReportDbContext>(),
            new BlobStorageService(Options.Create(settings ?? InternalSettings())),
            RetentionParticipantSettings.FromConfiguration(new ConfigurationBuilder().Build()),
            NullLogger<ReportRetentionScrubber>.Instance);

        return await scrubber.ScrubAsync(facilityId ?? _facilityId, reportScheduleId, mode);
    }

    private BlobStorageSettings InternalSettings()
    {
        return new BlobStorageSettings
        {
            ConnectionString = _connectionString,
            BlobContainerName = _internal.Name,
            BlobRoot = BlobRoot
        };
    }

    // A report with a patient in every table that refers to its files or lists its resources.
    private async Task<ReportSchedule> SeedReportAsync(Func<string, string?>? changeUri = null,
                                                       ReportRetentionStatus status = ReportRetentionStatus.PendingDeletion,
                                                       bool isDeleted = false)
    {
        var storage = new BlobStorageService(Options.Create(InternalSettings()));
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var model = new ReportScheduleModel
        {
            Id = Guid.NewGuid(),
            FacilityId = _facilityId,
            ReportStartDate = start,
            ReportTypes = [ReportType]
        };
        var folder = storage.GetUri(storage.CreateReportName(model, _facilityId))!.ToString();

        var schedule = new ReportSchedule
        {
            Id = model.Id,
            CreateDate = start.UtcDateTime,
            FacilityId = _facilityId,
            ReportStartDate = start,
            ReportEndDate = start.AddMonths(1),
            Frequency = Frequency.Monthly,
            Status = ScheduleStatus.Submitted,
            CompletedDate = start.AddMonths(1),
            IsDeleted = isDeleted,
            RetentionStatus = status,
            PayloadRootUri = changeUri is null ? folder : changeUri(folder)
        };
        schedule.ReportTypes.Add(new ScheduleReportType { ReportType = ReportType });
        schedule.ReportEntries.Add(new ReportEntry
        {
            Id = Guid.NewGuid(),
            CreateDate = start.UtcDateTime,
            FacilityId = _facilityId,
            PatientId = "1",
            AggregateReportUri = $"{folder}/patient-1.ndjson",
            AggregateReportBlobName = $"{FolderOf(schedule)}/patient-1.ndjson",
            MeasureReports =
            {
                new EntryMeasureReport
                {
                    ReportType = ReportType,
                    Status = MeasureReportStatus.ReadyForValidation,
                    MeasureReportUri = $"{folder}/patient-1-ach.mr",
                    MeasureReportFileName = $"{FolderOf(schedule)}/patient-1-ach.mr"
                }
            }
        });
        schedule.ReportResources.Add(new ReportResource
        {
            Id = Guid.NewGuid(),
            CreateDate = start.UtcDateTime,
            FacilityId = _facilityId,
            PatientId = "1",
            MeasureReportId = "measure-report",
            ResourceType = "Condition",
            ResourceId = "condition"
        });

        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        context.ReportSchedule.Add(schedule);
        await context.SaveChangesAsync();

        return schedule;
    }

    private string FolderOf(ReportSchedule schedule)
    {
        var storage = new BlobStorageService(Options.Create(InternalSettings()));
        return storage.GetBlobName(storage.CreateReportName(
            new ReportScheduleModel
            {
                Id = schedule.Id,
                FacilityId = _facilityId,
                ReportStartDate = schedule.ReportStartDate,
                ReportTypes = [ReportType]
            },
            _facilityId));
    }

    // Every kind of file Link writes to a report's folder: Report's patient bundle and manifest, the bundle it
    // aggregates by appending, and MeasureEval's measure report.
    private async Task<List<string>> UploadFilesAsync(BlobContainerClient container, ReportSchedule schedule)
    {
        var folder = FolderOf(schedule);
        List<string> files = [$"{folder}/patient-1.ndjson", $"{folder}/manifest.ndjson", $"{folder}/patient-1-ach.mr"];
        foreach (var file in files)
        {
            await UploadAsync(container, file);
        }

        var appended = $"{folder}/patient-2.ndjson";
        await container.GetAppendBlobClient(appended).CreateAsync();
        await container.GetAppendBlobClient(appended).AppendBlockAsync(new MemoryStream("appended"u8.ToArray()));
        files.Add(appended);

        return files;
    }

    private static async Task UploadAsync(BlobContainerClient container, string name)
    {
        await container.GetBlobClient(name).UploadAsync(BinaryData.FromString($"content of {name}"));
    }

    private static async Task<List<string>> ListAsync(BlobContainerClient container)
    {
        var names = new List<string>();
        await foreach (var blob in container.GetBlobsAsync())
        {
            names.Add(blob.Name);
        }

        return names.Order().ToList();
    }

    private static async Task<List<string>> ReadAllAsync(BlobContainerClient container)
    {
        var contents = new List<string>();
        await foreach (var blob in container.GetBlobsAsync())
        {
            var content = await container.GetBlobClient(blob.Name).DownloadContentAsync();
            contents.Add($"{blob.Name} {blob.Properties.ETag} {content.Value.Content}");
        }

        return contents;
    }

    // Every column of every row of every table in Report's model except Quartz's job store.
    private async Task<List<string>> SnapshotDatabaseAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ReportDbContext>();
        var tables = context.Model.GetEntityTypes()
            .Where(t => t.GetTableName()?.StartsWith("QRTZ_") == false)
            .Select(t => t.GetTableName()!)
            .Distinct();
        await context.Database.OpenConnectionAsync();

        var rows = new List<string>();
        foreach (var table in tables)
        {
            await using DbCommand command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT * FROM [{table}]";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var values = new object[reader.FieldCount];
                reader.GetValues(values);
                rows.Add($"{table}|{string.Join('|', values)}");
            }
        }

        return rows.Order(StringComparer.Ordinal).ToList();
    }
}
