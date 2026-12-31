using Azure.Storage.Blobs;
using Hl7.Fhir.Model;
using LantanaGroup.Link.MeasureEvalFirely.Data.Entities;
using LantanaGroup.Link.Sdk.Clients;

namespace LantanaGroup.Link.MeasureEvalFirely.Services;

/// <summary>
/// Where a patient's .mr file is.
/// </summary>
/// <param name="Uri">Its full address, below the location that Report chose.</param>
/// <param name="BlobName">Its name in the internal container.</param>
public sealed record StoredPayload(string Uri, string BlobName);

/// <summary>
/// Writes a patient's .mr file to the folder of its report.
/// </summary>
public class PatientPayloadStore(BlobContainerClient container, IReportServiceClient reports)
{
    /// <summary>
    /// Stores an evaluated report, replacing the file of an earlier try.
    /// </summary>
    public virtual async Task<StoredPayload> StoreAsync(
        string patientId,
        PatientEvaluationReport report,
        MeasureReport measureReport,
        CancellationToken cancellationToken)
    {
        var schedule = await reports.GetScheduleAsync(report.ReportTrackingId, cancellationToken);
        if (!schedule.IsSuccessStatusCode || string.IsNullOrEmpty(schedule.Body?.PayloadRootUri))
        {
            throw new InvalidOperationException(
                $"Report returned no payload location for report {report.ReportTrackingId} (status {schedule.StatusCode}).");
        }

        var uri = $"{schedule.Body.PayloadRootUri.TrimEnd('/')}/patient-{patientId}-{report.ReportType}.mr";
        var blobName = GetBlobName(uri, container.Name);
        await container.GetBlobClient(blobName)
                       .UploadAsync(BinaryData.FromString(PatientPayload.Write(measureReport)), overwrite: true, cancellationToken);
        return new StoredPayload(uri, blobName);
    }

    /// <summary>
    /// Removes the host, and everything up to and including the container, from a blob's address.
    /// </summary>
    internal static string GetBlobName(string address, string containerName)
    {
        var path = address.Contains("://") ? Uri.UnescapeDataString(new Uri(address).AbsolutePath) : address;
        var prefix = $"/{containerName}/";
        var index = path.IndexOf(prefix, StringComparison.Ordinal);
        return index < 0 ? path : path[(index + prefix.Length)..];
    }
}
