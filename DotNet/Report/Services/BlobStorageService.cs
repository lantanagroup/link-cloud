using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Hl7.Fhir.Model;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Utilities;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace LantanaGroup.Link.Report.Services
{
    public class BlobStorageService : IInternalReportStorage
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

        /// <inheritdoc />
        /// <remarks>
        /// Every check refuses rather than guesses. Deleting from the wrong folder would destroy another
        /// report's files, and finding nothing in it would record this report's files as deleted.
        /// </remarks>
        public string ResolveReportPrefix(ReportScheduleModel reportSchedule)
        {
            ArgumentNullException.ThrowIfNull(reportSchedule);

            if (_containerClient == null)
            {
                throw new ReportScrubException("Internal storage is not configured");
            }

            string reportName = GetReportName(reportSchedule);
            string folder = GetBlobName(reportName);

            if (!string.IsNullOrWhiteSpace(reportSchedule.PayloadRootUri))
            {
                RequireInternalFolder(reportSchedule.PayloadRootUri, folder);
            }

            // Folders were not unique to a report before LNK-4152, so one that lacks the report's id may be shared.
            if (!reportName.EndsWith(reportSchedule.Id.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                throw new ReportScrubException("The report's payload root does not end in the report's id");
            }

            return folder + "/";
        }

        /// <inheritdoc />
        public async Task<long> DeleteByPrefixAsync(string prefix, int maxParallelism, CancellationToken cancellationToken)
        {
            // A blank prefix would match the whole container.
            if (string.IsNullOrWhiteSpace(prefix?.Trim('/')) || !prefix.EndsWith('/'))
            {
                throw new ArgumentException("The prefix must name a folder and end in a slash.", nameof(prefix));
            }

            if (_containerClient == null)
            {
                throw new ReportScrubException("Internal storage is not configured");
            }

            long deleted = 0;

            try
            {
                await Parallel.ForEachAsync(
                    _containerClient.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, cancellationToken),
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = maxParallelism,
                        CancellationToken = cancellationToken
                    },
                    async (blob, _) =>
                    {
                        // The caller's token, not the loop's: when one delete fails, those already under way
                        // still finish and are counted.
                        var response = await _containerClient
                            .GetBlobClient(blob.Name)
                            .DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots,
                                                 cancellationToken: cancellationToken);
                        if (response.Value)
                        {
                            Interlocked.Increment(ref deleted);
                        }
                    });
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new ReportScrubException("Deleting the report's files from internal storage failed",
                                               Interlocked.Read(ref deleted),
                                               ex);
            }

            return deleted;
        }

        private void RequireInternalFolder(string payloadRootUri, string folder)
        {
            if (!Uri.TryCreate(payloadRootUri, UriKind.Absolute, out var uri))
            {
                throw new ReportScrubException("The report's payload root is not a valid URI");
            }

            BlobUriBuilder payloadRoot = new(uri);
            BlobUriBuilder container = new(_containerClient!.Uri);

            if (!string.Equals(payloadRoot.AccountName, container.AccountName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(payloadRoot.BlobContainerName, container.BlobContainerName, StringComparison.Ordinal))
            {
                throw new ReportScrubException("The report's payload root is not in the internal container");
            }

            // Differs when BlobRoot has changed since the report was created.
            if (!string.Equals(payloadRoot.BlobName.Trim('/'), folder, StringComparison.Ordinal))
            {
                throw new ReportScrubException("The report's payload root is not under the configured blob root");
            }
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
}
