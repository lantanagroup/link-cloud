using System.Net.Http.Headers;
using LantanaGroup.Link.Sdk.Clients;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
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
     * <param name="allowPartial">Allows diagnostics exports to download the internal files already available for an incomplete report.</param>
     * <remarks>Gets information about the report from the report service in order to construct the directory/path for the report.
     * A report whose clinical data is pending deletion or has been removed is refused with 409, for internal and external storage alike.</remarks>
     */
    [HttpGet("{facilityId}/{reportId}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DownloadReport(
        [FromRoute] string facilityId,
        [FromRoute] string reportId,
        [FromQuery] bool external = false,
        CancellationToken cancellationToken = default,
        [FromQuery] bool allowPartial = false)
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
                reportResponse.StatusCode.SanitizeForLog(), reportResponse.RequestUrl?.Sanitize());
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

        // Completed or CompletedNotSubmitted, with its files whole. See ReportStatusRules.CanDownload.
        var internalDiagnosticsDownload = allowPartial && !external;
        if (!internalDiagnosticsDownload && !ReportStatusRules.CanDownload(schedule.ReportStatus, schedule.CompletedDate))
        {
            return Problem(
                detail: "This report has not completed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (internalDiagnosticsDownload && string.IsNullOrWhiteSpace(schedule.PayloadRootUri))
        {
            return Problem(detail: "This report has no stored files available for diagnostics.",
                statusCode: StatusCodes.Status404NotFound);
        }

        if (schedule.PayloadRootUri is null)
        {
            logger.LogError("Missing 'payloadRootUri' in the response.");
            throw new Exception("Missing 'payloadRootUri' in the response.");
        }

        var payloadRoot = schedule.PayloadRootUri;
        var reportTypes = schedule.ReportTypes;

        // The first blob is opened before the ZIP is created, so initial storage
        // failures return an error status. Later streaming failures abort the response.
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
    /// Downloads one report entry's NDJSON and MeasureReport files as a ZIP archive.
    /// </summary>
    /// <param name="entryId">The ID of the report entry.</param>
    /// <param name="cancellationToken">Token that cancels metadata reads and the ZIP write.</param>
    /// <remarks>
    /// The entry and schedule metadata are read from the Report service. Clinical data for reports
    /// pending deletion or already scrubbed is not downloadable.
    /// </remarks>
    [HttpGet("entries/{entryId}/files")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DownloadReportEntryFiles(
        [FromRoute] string entryId,
        CancellationToken cancellationToken = default)
    {
        var sanitizedEntryId = entryId.SanitizeAndRemove();
        if (string.IsNullOrWhiteSpace(sanitizedEntryId))
            return BadRequest("entryId must not be null, empty, or white space");

        if (!Guid.TryParse(sanitizedEntryId, out var parsedEntryId))
            return BadRequest("Invalid Id format");

        var entryResponse = await reportServiceClient.GetEntryByIdAsync(sanitizedEntryId, cancellationToken);
        if (!entryResponse.IsSuccessStatusCode)
        {
            if (entryResponse.StatusCode == 0)
                throw new HttpRequestException("Unable to retrieve report entry metadata from the Report service.");

            logger.LogError("Report service returned {StatusCode} for report entry {EntryId}.",
                entryResponse.StatusCode.SanitizeForLog(), parsedEntryId.SanitizeForLog());
            return StatusCode(entryResponse.StatusCode, "Unable to retrieve report entry metadata.");
        }

        var entry = entryResponse.Body
            ?? throw new InvalidOperationException("Report service returned an empty report entry response.");

        var reportResponse = await reportServiceClient.GetScheduleAsync(entry.ReportScheduleId.ToString(), cancellationToken);
        if (!reportResponse.IsSuccessStatusCode)
        {
            if (reportResponse.StatusCode == 0)
                throw new HttpRequestException("Unable to retrieve report metadata from the Report service.");

            logger.LogError("Report service returned {StatusCode} for report {ReportId}.",
                reportResponse.StatusCode.SanitizeForLog(), entry.ReportScheduleId.SanitizeForLog());
            return StatusCode(reportResponse.StatusCode, "Unable to retrieve report metadata.");
        }

        var schedule = reportResponse.Body
            ?? throw new InvalidOperationException("Report service returned an empty schedule response.");

        if (schedule.RetentionStatus.ClinicalDataUnavailableDetail() is { } unavailableDetail)
        {
            logger.LogInformation("Refused the download of report entry {EntryId}: retention status is {RetentionStatus}.",
                parsedEntryId.SanitizeForLog(), schedule.RetentionStatus.SanitizeForLog());
            return Problem(
                detail: $"{unavailableDetail} It can no longer be downloaded.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (!ReportStatusRules.CanDownloadPatientFiles(entry.PatientReportingStatus))
        {
            return Problem(
                detail: "This report entry has not completed.",
                statusCode: StatusCodes.Status409Conflict);
        }

        if (schedule.PayloadRootUri is null)
        {
            logger.LogError("Missing 'payloadRootUri' for report {ReportId}.", entry.ReportScheduleId.SanitizeForLog());
            throw new InvalidOperationException("Missing 'payloadRootUri' in the report response.");
        }

        var blobNames = new[] { entry.AggregateReportBlobName }
            .Concat(entry.MeasureReports.Select(measureReport => measureReport.MeasureReportFileName))
            .Where(blobName => !string.IsNullOrWhiteSpace(blobName))
            .Select(blobName => blobName!)
            .Where(blobName =>
                blobName.EndsWith(".ndjson", StringComparison.OrdinalIgnoreCase) ||
                blobName.EndsWith(".mr", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (blobNames.Length == 0)
            return NotFound("No downloadable files are available for this report entry.");

        if (!blobStorageService.HasInternalClient())
            throw new InvalidOperationException("Not configured for internal blob storage.");

        var payloadRoot = schedule.PayloadRootUri;
        return new ZipAttachmentResult($"{entry.PatientId}.zip", (body, token) =>
            blobStorageService.WriteReportEntryAsZipAsync(payloadRoot, blobNames, body, token));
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

            await SubmissionZipResponse.CopyToAsync(response.BodyWriter, _write, context.HttpContext.RequestAborted);
        }
    }
}
