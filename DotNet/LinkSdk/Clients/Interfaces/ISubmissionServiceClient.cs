using LantanaGroup.Link.Sdk.ApiClient;

namespace LantanaGroup.Link.Sdk.Clients;

public interface ISubmissionServiceClient
{
    /// <summary>
    /// Buffers the submission ZIP. Health checks use this. A census download
    /// must use <see cref="CopySubmissionAsync"/> instead. Answers 409, with the reason on the Problem
    /// Details, when the report's clinical data is pending deletion or has been removed by a retention
    /// cleanup, whether or not <paramref name="external"/> is set.
    /// </summary>
    Task<LinkApiResponse<byte[]>> DownloadSubmissionAsync(string facilityId, string reportId, bool external = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies the submission ZIP into <paramref name="destination"/> without
    /// buffering the response body. The response is read as soon as headers
    /// arrive (<see cref="System.Net.Http.HttpCompletionOption.ResponseHeadersRead"/>). Nothing is copied
    /// when the service answers 409 because the report's clinical data is pending deletion or has been
    /// removed by a retention cleanup.
    /// </summary>
    Task<SubmissionDownloadResult> CopySubmissionAsync(
        string facilityId,
        string reportId,
        Stream destination,
        bool external = true,
        CancellationToken cancellationToken = default);

    /// <summary>Streams available internal report files for diagnostics, including files from incomplete reports.</summary>
    Task<SubmissionDownloadResult> CopyDiagnosticSubmissionAsync(
        string facilityId, string reportId, Stream destination, CancellationToken cancellationToken = default);

    /// <summary>Streams a report entry's ZIP into <paramref name="destination"/> on success.</summary>
    Task<SubmissionDownloadResult> CopyReportEntryFilesAsync(
        Guid entryId, Stream destination, CancellationToken cancellationToken = default);
}
