using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using System.Runtime.CompilerServices;
using Azure.Storage.Blobs.Specialized;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace LantanaGroup.Link.Report.Services
{
    public class BlobStorageService
    {
        private readonly BlobStorageSettings _settings;
        private readonly BlobContainerClient? _containerClient;

        public BlobStorageService(IOptions<BlobStorageSettings> settings)
        {
            _settings = settings.Value;
            if (_settings.ConnectionString != null)
            {
                _containerClient = new BlobContainerClient(_settings.ConnectionString, _settings.BlobContainerName);
            }
        }

        /// <summary>
        /// Names a new report's folder after the facility's NHSN org id (or its facility id when it has
        /// none). Called once, when the schedule is created; the result is persisted as
        /// <see cref="ReportScheduleModel.PayloadRootUri"/>.
        /// </summary>
        public string CreateReportName(ReportScheduleModel reportSchedule, string nhsnOrgId)
        {
            return ReportHelpers.GetReportName(
                reportSchedule.Id,
                nhsnOrgId,
                reportSchedule.ReportTypes,
                reportSchedule.ReportStartDate.UtcDateTime);
        }

        /// <summary>
        /// Returns the name of an existing report's folder. It is read back from the persisted
        /// <see cref="ReportScheduleModel.PayloadRootUri"/> rather than recomputed, so setting or changing a
        /// facility's NHSN org id mid-report cannot split one report across two folders. Only a schedule
        /// with no persisted URI falls back to the facility id.
        /// </summary>
        public string GetReportName(ReportScheduleModel reportSchedule)
        {
            if (TryGetReportNameFromUri(reportSchedule.PayloadRootUri, out var reportName))
            {
                return reportName;
            }

            return ReportHelpers.GetReportName(
                reportSchedule.Id,
                reportSchedule.FacilityId,
                reportSchedule.ReportTypes,
                reportSchedule.ReportStartDate.UtcDateTime);
        }

        public string GetBlobName(params string[] segments)
        {
            IEnumerable<string> enumerable = segments;
            if (!string.IsNullOrEmpty(_settings.BlobRoot))
            {
                enumerable = enumerable.Prepend(_settings.BlobRoot);
            }
            return string.Join('/', enumerable.Select(component => component.Trim('/')));
        }

        public Uri? GetUri(params string[] segments)
        {
            if (_containerClient == null)
            {
                return null;
            }
            BlobUriBuilder uriBuilder = new(_containerClient.Uri)
            {
                BlobName = GetBlobName(segments)
            };
            return uriBuilder.ToUri();
        }

        public virtual async Task<Uri?> UploadAsync(
            ReportScheduleModel reportSchedule,
            PatientSubmissionModel patientSubmission,
            CancellationToken cancellationToken = default)
        {
            if (_containerClient == null)
            {
                throw new Exception("ABS Container Client is null when attempting to upload patient submission");
            }
            string reportName = GetReportName(reportSchedule);
            string bundleName = $"patient-{patientSubmission.PatientId}.ndjson";
            string blobName = GetBlobName(reportName, bundleName);
            BlockBlobClient blobClient = _containerClient.GetBlockBlobClient(blobName);
            BlockBlobOpenWriteOptions blobOptions = new()
            {
                HttpHeaders = new()
                {
                    ContentType = "application/x-ndjson"
                }
            };
            using Stream stream = await blobClient.OpenWriteAsync(true, blobOptions, cancellationToken);
            ReadOnlyMemory<byte> lineFeed = new([0x0a]);
            foreach (Bundle.EntryComponent entry in patientSubmission.Bundle.Entry)
            {
                await JsonSerializer.SerializeAsync(stream, entry.Resource, LinkFhirSerializerOptions.ForFhirLenientSerialization, cancellationToken);
                await stream.WriteAsync(lineFeed, cancellationToken);
            }
            return blobClient.Uri;
        }

        public virtual async Task<Uri?> UploadManifestAsync(ReportScheduleModel reportSchedule, IEnumerable<Resource> resources, CancellationToken cancellationToken = default)
        {
            if (_containerClient == null)
            {
                throw new Exception("ABS Container Client is null when attempting to upload manifest file");
            }

            string reportName = GetReportName(reportSchedule);
            string bundleName = "manifest.ndjson";
            string blobName = GetBlobName(reportName, bundleName);
            BlockBlobClient blobClient = _containerClient.GetBlockBlobClient(blobName);
            BlockBlobOpenWriteOptions blobOptions = new()
            {
                HttpHeaders = new()
                {
                    ContentType = FhirNdjsonWriter.ContentType
                }
            };
            using Stream stream = await blobClient.OpenWriteAsync(true, blobOptions, cancellationToken);
            await FhirNdjsonWriter.WriteAsync(stream, resources, cancellationToken);

            return blobClient.Uri;
        }

        /// <summary>
        /// Content-Length of each existing <c>patient-{id}.ndjson</c> in the report folder.
        /// Lengths come from a paged listing of that folder, which is the same folder the patient
        /// files are written to. A patient with no listed file is omitted. A listed patient file
        /// with no content length, and any storage failure including a missing container, is thrown
        /// so the manifest is not written with those lengths silently dropped.
        /// </summary>
        public virtual async Task<IReadOnlyList<PatientFileLength>> GetPatientFileLengthsAsync(
            ReportScheduleModel reportSchedule,
            IEnumerable<string> patientIds,
            CancellationToken cancellationToken = default)
        {
            if (_containerClient == null)
            {
                throw new InvalidOperationException("ABS Container Client is null when attempting to read patient file lengths");
            }

            var expectedNames = patientIds
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.Ordinal)
                .Select(id => $"patient-{id}.ndjson")
                .ToHashSet(StringComparer.Ordinal);

            if (expectedNames.Count == 0)
            {
                return [];
            }

            // Trailing slash keeps the list inside this report folder. Without it, a sibling
            // folder that shares the name as a prefix would be included.
            var prefix = GetBlobName(GetReportName(reportSchedule)).TrimEnd('/') + "/";
            var found = new Dictionary<string, long>(StringComparer.Ordinal);

            cancellationToken.ThrowIfCancellationRequested();
            await foreach (var page in ListReportFolderPages(prefix, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var blob in page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!TryReadListedPatientFile(prefix, blob, expectedNames, out var name, out var length))
                    {
                        continue;
                    }

                    found[name] = length;
                }
            }

            return found
                .Select(pair => new PatientFileLength(pair.Key, pair.Value))
                .OrderBy(file => file.Name, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>
        /// Pages of blobs under <paramref name="prefix"/>. The caller checks
        /// <paramref name="cancellationToken"/> between pages.
        /// </summary>
        protected virtual async IAsyncEnumerable<IReadOnlyList<ListedReportBlob>> ListReportFolderPages(
            string prefix,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            if (_containerClient == null)
            {
                throw new InvalidOperationException("ABS Container Client is null when attempting to read patient file lengths");
            }

            await foreach (var page in _containerClient
                               .GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken)
                               .AsPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var listed = new List<ListedReportBlob>(page.Values.Count);
                foreach (var blob in page.Values)
                {
                    listed.Add(new ListedReportBlob(blob.Name, blob.Properties.ContentLength));
                }

                yield return listed;
            }
        }

        /// <summary>
        /// A blob from the report-folder listing. <paramref name="ContentLength"/> is null when
        /// the listing did not carry one.
        /// </summary>
        protected readonly record struct ListedReportBlob(string Name, long? ContentLength);

        /// <summary>
        /// True when <paramref name="blob"/> is one of the requested patient files directly in
        /// <paramref name="prefix"/>. Anything else in the listing, including the manifest, is ignored.
        /// A requested file with no content length throws.
        /// </summary>
        private static bool TryReadListedPatientFile(
            string prefix,
            ListedReportBlob blob,
            HashSet<string> expectedNames,
            out string name,
            out long length)
        {
            name = string.Empty;
            length = 0;

            if (string.IsNullOrEmpty(blob.Name) || !blob.Name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            var relative = blob.Name[prefix.Length..];
            if (!expectedNames.Contains(relative))
            {
                return false;
            }

            if (blob.ContentLength is not long bytes)
            {
                throw new InvalidOperationException($"Patient file '{blob.Name}' was listed without a content length.");
            }

            name = relative;
            length = bytes;
            return true;
        }

        private static bool TryGetReportNameFromUri(string? payloadRootUri, out string reportName)
        {
            reportName = string.Empty;

            if (string.IsNullOrWhiteSpace(payloadRootUri) ||
                !Uri.TryCreate(payloadRootUri, UriKind.Absolute, out var uri))
            {
                return false;
            }

            // The URI is GetUri(reportName), so its blob name is the report name, under BlobRoot when one is set.
            var blobName = new BlobUriBuilder(uri).BlobName.TrimEnd('/');
            reportName = blobName[(blobName.LastIndexOf('/') + 1)..];

            return reportName.Length > 0;
        }
    }

    /// <summary>
    /// File name as it appears in the manifest (<c>patient-{id}.ndjson</c>, not the folder path)
    /// and the blob's Content-Length.
    /// </summary>
    public readonly record struct PatientFileLength(string Name, long ContentLength);
}
