using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Services;
using Moq;
using Task = System.Threading.Tasks.Task;

namespace UnitTests.Report;

/// <summary>
/// Covers deleting a report's folder when storage has real directories (hierarchical namespace), which Azurite
/// does not support.
/// </summary>
[Trait("Category", "UnitTests")]
public class ReportBlobStorageServiceDeleteTests
{
    private const string Folder = "root/report-1";
    private const string Prefix = Folder + "/";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeleteByPrefixAsync_NestedDirectories_DeletesEverythingAndCountsOnlyFiles(bool listsOwnFolder)
    {
        var container = new FakeContainer { ListsOwnFolder = listsOwnFolder };
        container.AddDirectories("root", Folder, $"{Folder}/a", $"{Folder}/a/b", "root/report-10");
        container.AddFiles($"{Folder}/a/b/patient-1.ndjson", $"{Folder}/a/patient-2.ndjson", "root/report-10/other.ndjson");
        container.AddFiles(Enumerable.Range(0, 40).Select(i => $"{Folder}/patient-{i}.mr").ToArray());

        var deleted = await container.CreateService().DeleteByPrefixAsync(Prefix, 4, CancellationToken.None);

        Assert.Equal(42, deleted);
        Assert.Equal(["root", "root/report-10", "root/report-10/other.ndjson"], container.Names);
    }

    [Fact]
    public async Task DeleteByPrefixAsync_RunTwice_DeletesNothingTheSecondTime()
    {
        var container = new FakeContainer();
        container.AddDirectories("root", Folder);
        container.AddFiles($"{Folder}/manifest.ndjson");
        var service = container.CreateService();

        Assert.Equal(1, await service.DeleteByPrefixAsync(Prefix, 4, CancellationToken.None));
        Assert.Equal(0, await service.DeleteByPrefixAsync(Prefix, 4, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteByPrefixAsync_FlatNamespace_LeavesABlobNamedLikeTheFolder()
    {
        var container = new FakeContainer();
        container.AddFiles(Folder, $"{Folder}/manifest.ndjson");

        var deleted = await container.CreateService().DeleteByPrefixAsync(Prefix, 4, CancellationToken.None);

        Assert.Equal(1, deleted);
        Assert.Equal([Folder], container.Names);
    }

    [Fact]
    public async Task DeleteByPrefixAsync_DirectoryCannotBeDeleted_ThrowsWithTheNumberOfFilesDeleted()
    {
        var container = new FakeContainer { Undeletable = $"{Folder}/a" };
        container.AddDirectories("root", Folder, $"{Folder}/a");
        container.AddFiles($"{Folder}/a/patient-1.ndjson", $"{Folder}/manifest.ndjson");

        var exception = await Assert.ThrowsAsync<ReportScrubException>(
            () => container.CreateService().DeleteByPrefixAsync(Prefix, 4, CancellationToken.None));

        Assert.Equal(2, exception.RecordsDeleted);
        Assert.Equal(409, Assert.IsType<RequestFailedException>(exception.InnerException).Status);
    }

    /// <summary>
    /// A container that refuses to delete a directory with contents, as storage does.
    /// </summary>
    private sealed class FakeContainer
    {
        // Name, and whether it is a directory. Also the lock for itself: files are deleted in parallel.
        private readonly SortedDictionary<string, bool> _items = new(StringComparer.Ordinal);

        public bool ListsOwnFolder { get; init; }

        public string? Undeletable { get; init; }

        public IEnumerable<string> Names => _items.Keys;

        public void AddDirectories(params string[] names) => Array.ForEach(names, name => _items.Add(name, true));

        public void AddFiles(params string[] names) => Array.ForEach(names, name => _items.Add(name, false));

        public BlobStorageService CreateService()
        {
            var container = new Mock<BlobContainerClient>();
            container
                .Setup(c => c.GetBlobsAsync(It.IsAny<BlobTraits>(), It.IsAny<BlobStates>(), It.IsAny<string>(),
                                            It.IsAny<CancellationToken>()))
                .Returns((BlobTraits traits, BlobStates _, string prefix, CancellationToken _) => List(traits, prefix));
            container.Setup(c => c.GetBlobClient(It.IsAny<string>())).Returns((string name) => CreateClient(name));

            return new BlobStorageService(new BlobStorageSettings(), container.Object);
        }

        private AsyncPageable<BlobItem> List(BlobTraits traits, string prefix)
        {
            // Storage returns metadata only when it is asked for.
            var items = _items
                .Where(item => item.Key.StartsWith(prefix, StringComparison.Ordinal) ||
                               (ListsOwnFolder && item.Key == prefix.TrimEnd('/')))
                .Select(item => BlobsModelFactory.BlobItem(
                    name: item.Key,
                    metadata: traits.HasFlag(BlobTraits.Metadata) ? MetadataOf(item.Value) : null))
                .ToList();

            return AsyncPageable<BlobItem>.FromPages([Page<BlobItem>.FromValues(items, null, Mock.Of<Response>())]);
        }

        private BlobClient CreateClient(string name)
        {
            var client = new Mock<BlobClient>();
            client
                .Setup(c => c.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(),
                                                  It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult(Response.FromValue(Delete(name), Mock.Of<Response>())));
            client
                .Setup(c => c.GetPropertiesAsync(It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult(Response.FromValue(GetProperties(name), Mock.Of<Response>())));
            return client.Object;
        }

        private bool Delete(string name)
        {
            lock (_items)
            {
                var isNotEmpty = _items.TryGetValue(name, out var isDirectory) && isDirectory &&
                                 _items.Keys.Any(key => key.StartsWith(name + "/", StringComparison.Ordinal));
                if (isNotEmpty || name == Undeletable)
                {
                    throw new RequestFailedException(409, "Not empty", "DirectoryIsNotEmpty", null);
                }

                return _items.Remove(name);
            }
        }

        private BlobProperties GetProperties(string name)
        {
            return _items.TryGetValue(name, out var isDirectory)
                ? BlobsModelFactory.BlobProperties(metadata: MetadataOf(isDirectory))
                : throw new RequestFailedException(404, "Not found", "BlobNotFound", null);
        }

        private static Dictionary<string, string> MetadataOf(bool isDirectory)
        {
            return isDirectory ? new() { ["hdi_isfolder"] = "true" } : [];
        }
    }
}
