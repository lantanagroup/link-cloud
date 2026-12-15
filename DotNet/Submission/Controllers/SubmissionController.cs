using System.Net.Http.Headers;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Submission.Application.Config;
using LantanaGroup.Link.Submission.Application.Interfaces;
using LantanaGroup.Link.Submission.Application.Services;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace LantanaGroup.Link.Submission.Controllers;

[Route("api/[controller]")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class SubmissionController(
    ILogger<SubmissionController> logger,
    IOptions<SubmissionServiceConfig> config,
    PathNamingService pathNamingService,
    IReportServiceClient reportServiceClient,
    IStorageService blobStorageService) : Controller
{
    /**
     * Downloads the specified report's data as a ZIP archive
     * <param name="facilityId">The ID of the facility</param>
     * <param name="reportId">The ID of the report to download</param>
     * <param name="external">Whether to download from external or internal (default) storage</param>
     * <param name="cancellationToken">Token that cancels the metadata read and the ZIP write.</param>
     * <remarks>Gets information about the report from the report service in order to construct the directory/path for the report.
     * A report whose clinical data is pending deletion or has been removed is refused with 409, for internal and external storage alike.</remarks>
     */
    [HttpGet("{facilityId}/{reportId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DownloadReport(
        [FromRoute] string facilityId,
        [FromRoute] string reportId,
        [FromQuery] bool external = false,
        CancellationToken cancellationToken = default)
    {
        string sanitizedFacilityId = facilityId.SanitizeAndRemove();

        if (string.IsNullOrWhiteSpace(sanitizedFacilityId))
        {
            return BadRequest("facilityId must not be null, empty, or white space");
        }

        var sanitizedReportId = reportId.SanitizeAndRemove();

        if (string.IsNullOrWhiteSpace(sanitizedReportId))
        {
            return BadRequest("ReportId must not be null, empty, or white space");
        }

        var reportResponse = await reportServiceClient.GetScheduleAsync(sanitizedReportId, cancellationToken);
        if (!reportResponse.IsSuccessStatusCode)
        {
            if (reportResponse.StatusCode == 0)
            {
                throw new HttpRequestException("Unable to retrieve report metadata from the Report service.");
            }

            logger.LogError("Report service returned {StatusCode} for {ReportUrl}.",
                reportResponse.StatusCode, reportResponse.RequestUrl?.Sanitize());
            return StatusCode(reportResponse.StatusCode, "Unable to retrieve report metadata.");
        }

        var schedule = reportResponse.Body
            ?? throw new InvalidOperationException("Report service returned an empty schedule response.");

        // Before anything else is read from the schedule: a scrubbed report may no longer have a payload
        // root, and that is not an error. The external copy is the same clinical data, so it is refused too.
        if (schedule.RetentionStatus.ClinicalDataUnavailableDetail() is { } unavailableDetail)
        {
            var retentionStatus = schedule.RetentionStatus;
            logger.LogInformation("Refused the download of report {ReportId}: retention status is {RetentionStatus}.", sanitizedReportId.Sanitize(), retentionStatus);
            return Problem(
                detail: $"{unavailableDetail} It can no longer be downloaded.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (schedule.PayloadRootUri is null)
        {
            logger.LogError("Missing 'payloadRootUri' in the response.");
            throw new Exception("Missing 'payloadRootUri' in the response.");
        }

        var payloadRoot = schedule.PayloadRootUri;
        var reportTypes = schedule.ReportTypes;

        // Metadata is loaded before the body starts, so a missing container still
        // returns an error status. The ZIP itself is written one blob at a time.
        if (external)
        {
            if (!blobStorageService.HasExternalClient())
                throw new InvalidOperationException("Not configured for external blob storage.");
        }
        else if (!blobStorageService.HasInternalClient())
        {
            throw new InvalidOperationException("Not configured for internal blob storage.");
        }

        return new ZipAttachmentResult($"{sanitizedReportId}.zip", (body, token) =>
            external
                ? blobStorageService.WriteExternalAsZipAsync(reportTypes, payloadRoot, body, token)
                : blobStorageService.WriteInternalAsZipAsync(payloadRoot, body, token));
    }

    /// <summary>
    /// Sends a ZIP attachment by writing it straight to the response body.
    /// </summary>
    private sealed class ZipAttachmentResult : IActionResult
    {
        private readonly string _fileName;
        private readonly Func<Stream, CancellationToken, Task> _write;

        public ZipAttachmentResult(string fileName, Func<Stream, CancellationToken, Task> write)
        {
            _fileName = fileName;
            _write = write;
        }

        public async Task ExecuteResultAsync(ActionContext context)
        {
            var response = context.HttpContext.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = "application/zip";
            response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
            {
                FileName = _fileName
            }.ToString();

            // ZipArchive finalizes with a synchronous write. Build the file first,
            // then copy it to the response so Kestrel never sees that write.
            await SubmissionZipResponse.CopyToAsync(response.Body, _write, context.HttpContext.RequestAborted);
        }
    }
}
