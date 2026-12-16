using System.IO.Compression;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Moq;
using Task = System.Threading.Tasks.Task;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace UnitTests.Submission
{
    [Trait("Category", "UnitTests")]
    public class BlobStorageServiceTests
    {
        [Theory]
        [InlineData("root", "facilityid_ach_20240101_abc", "manifest.ndjson", false, "root/facilityid_ach_20240101_abc/manifest.ndjson")]
        [InlineData("root", "facilityid_ach_20240101_abc", "manifest.ndjson", true,  "root/facilityid_ach_20240101_abc_manifest.ndjson")]
        [InlineData("root", "facilityid_ach_20240101_abc", "patient-p001.ndjson", false, "root/facilityid_ach_20240101_abc/patient-p001.ndjson")]
        [InlineData("root", "facilityid_ach_20240101_abc", "patient-p001.ndjson", true,  "root/facilityid_ach_20240101_abc_patient-p001.ndjson")]
        [InlineData(null,   "facilityid_ach_20240101_abc", "manifest.ndjson", false, "facilityid_ach_20240101_abc/manifest.ndjson")]
        [InlineData(null,   "facilityid_ach_20240101_abc", "manifest.ndjson", true,  "facilityid_ach_20240101_abc_manifest.ndjson")]
        public void GetExternalBlobName_ReturnsExpectedPath(
            string? blobRoot, string reportName, string bundleName, bool flatten, string expected)
        {
            var result = BlobStorageService.GetExternalBlobName(blobRoot, null, reportName, bundleName, flatten);

            Assert.Equal(expected, result);
        }

        [Fact]
        public void GetExternalBlobName_FlattenFalse_ProducesThreeSlashSegments()
        {
            var result = BlobStorageService.GetExternalBlobName("root", null, "report", "bundle.ndjson", false);

            Assert.Equal(3, result.Split('/').Length);
            Assert.EndsWith("/bundle.ndjson", result);
        }

        [Fact]
        public void GetExternalBlobName_FlattenTrue_ProducesTwoSlashSegments()
        {
            var result = BlobStorageService.GetExternalBlobName("root", null, "report", "bundle.ndjson", true);

            Assert.Equal(2, result.Split('/').Length);
            Assert.EndsWith("_bundle.ndjson", result);
        }

        [Fact]
        public void AddBlobStorageSettings_ShippedAppSettings_FailsStartupValidation()
        {
            // The shipped appsettings leave the connection strings and container names null for each environment
            // to supply.
            using var provider = BuildProvider(new Dictionary<string, string?>());

            var exception = Assert.Throws<AggregateException>(
                () => provider.GetRequiredService<IStartupValidator>().Validate());

            var failures = exception.InnerExceptions
                .Cast<OptionsValidationException>()
                .SelectMany(failure => failure.Failures)
                .ToList();
            Assert.Equal(4, failures.Count);
            Assert.Contains("InternalBlobStorage:ConnectionString is required.", failures);
            Assert.Contains("InternalBlobStorage:BlobContainerName is required.", failures);
            Assert.Contains("ExternalBlobStorage:ConnectionString is required.", failures);
            Assert.Contains("ExternalBlobStorage:BlobContainerName is required.", failures);
        }

        [Fact]
        public void AddBlobStorageSettings_RequiredSettingsSupplied_PassesStartupValidation()
        {
            using var provider = BuildProvider(RequiredSettings());

            provider.GetRequiredService<IStartupValidator>().Validate();
        }

        [Theory]
        [InlineData("InternalBlobStorage:ConnectionString", "")]
        [InlineData("InternalBlobStorage:BlobContainerName", "")]
        [InlineData("ExternalBlobStorage:ConnectionString", " ")]
        [InlineData("ExternalBlobStorage:BlobContainerName", " ")]
        public void AddBlobStorageSettings_OneRequiredSettingBlank_FailsStartupValidationNamingIt(string key,
                                                                                                  string value)
        {
            var settings = RequiredSettings();
            settings[key] = value;
            using var provider = BuildProvider(settings);

            var exception = Assert.Throws<OptionsValidationException>(
                () => provider.GetRequiredService<IStartupValidator>().Validate());

            Assert.Equal([$"{key} is required."], exception.Failures);
        }

        [Fact]
        public async Task WriteReportEntryAsZipAsync_DirectChild_WritesFile()
        {
            var container = new Mock<BlobContainerClient>();
            var blob = new Mock<BlobClient>();
            blob.Setup(client => client.OpenReadAsync(0, null, It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MemoryStream("payload"u8.ToArray()));
            container.Setup(client => client.GetBlobClient("report/file.ndjson")).Returns(blob.Object);
            using var destination = new MemoryStream();

            await CreateStorage(container.Object).WriteReportEntryAsZipAsync(
                "https://storage.example/container/report", ["report/file.ndjson"], destination);

            destination.Position = 0;
            using var archive = new ZipArchive(destination, ZipArchiveMode.Read);
            var entry = Assert.Single(archive.Entries);
            Assert.Equal("file.ndjson", entry.FullName);
            using var reader = new StreamReader(entry.Open());
            Assert.Equal("payload", await reader.ReadToEndAsync());
        }

        [Theory]
        [InlineData("other/file.ndjson", "outside its payload root")]
        [InlineData("report/", "not a file directly under its payload root")]
        [InlineData("report/sub/file.ndjson", "not a file directly under its payload root")]
        [InlineData("report/sub\\file.ndjson", "not a file directly under its payload root")]
        public async Task WriteReportEntryAsZipAsync_InvalidName_FailsBeforeWriting(string name, string reason)
        {
            var container = new Mock<BlobContainerClient>();
            using var destination = new MemoryStream();

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                CreateStorage(container.Object).WriteReportEntryAsZipAsync(
                    "https://storage.example/container/report", ["report/valid.ndjson", name], destination));

            Assert.Contains(reason, exception.Message);
            Assert.Equal(0L, destination.Length);
            container.VerifyNoOtherCalls();
        }

        private static BlobStorageService CreateStorage(BlobContainerClient container) => new(
            NullLogger<BlobStorageService>.Instance, Options.Create(new InternalBlobStorageSettings()),
            Options.Create(new ExternalBlobStorageSettings()), container, null);

        private static Dictionary<string, string?> RequiredSettings() => new()
        {
            ["InternalBlobStorage:ConnectionString"] = "UseDevelopmentStorage=true",
            ["InternalBlobStorage:BlobContainerName"] = "internal",
            ["ExternalBlobStorage:ConnectionString"] = "UseDevelopmentStorage=true",
            ["ExternalBlobStorage:BlobContainerName"] = "external"
        };

        private static ServiceProvider BuildProvider(Dictionary<string, string?> overrides)
        {
            var configuration = new ConfigurationBuilder()
                .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "Resources", "Submission", "appsettings.json"))
                .AddInMemoryCollection(overrides)
                .Build();

            return new ServiceCollection()
                .AddBlobStorageSettings(configuration)
                .BuildServiceProvider();
        }
    }
}
