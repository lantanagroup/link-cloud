using LantanaGroup.Link.Report.Application;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Data;
using LantanaGroup.Link.Report.Data.Entities;
using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.KafkaProducers;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Report.Services;
using LantanaGroup.Link.Report.Settings;
using LantanaGroup.Link.Shared.Application.SerDes;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Integration.Report;
using ReportingStatus = LantanaGroup.Link.Report.Domain.Enums.ReportingStatus;
using SubmissionStatus = LantanaGroup.Link.Report.Domain.Enums.SubmissionStatus;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using LifecycleReportStatus = LantanaGroup.Link.Shared.Application.Enums.Reporting.ReportStatus;

namespace LantanaGroup.Link.Report.Controllers
{
    [Route("api/schedules")]
    [Authorize(Policy = PolicyNames.IsLinkAdmin)]
    [ApiController]
    public class ReportScheduleController : ControllerBase
    {
        private readonly ILogger<ReportScheduleController> _logger;
        private readonly IDatabase _database;
        private readonly IReportScheduledManager _reportScheduledManager;
        private readonly ReportManifestProducer _reportManifestProducer;
        private readonly StuckReportSettings _stuckReportSettings;
        private readonly TimeProvider _timeProvider;

        public ReportScheduleController(ILogger<ReportScheduleController> logger, IDatabase database,
            IReportScheduledManager reportScheduledManager, ReportManifestProducer reportManifestProducer,
            StuckReportSettings stuckReportSettings, TimeProvider timeProvider)
        {
            _logger = logger;
            _database = database;
            _reportScheduledManager = reportScheduledManager;
            _reportManifestProducer = reportManifestProducer;
            _stuckReportSettings = stuckReportSettings;
            _timeProvider = timeProvider;
        }

        /// <summary>
        /// Returns a scheduled report record for the given report schedule Id
        /// </summary>
        /// <param name="id"></param>
        /// <param name="includeDeleted">
        /// When set to <c>true</c>, includes soft-deleted report schedules.
        /// Defaults to <c>false</c>.
        /// </param>
        [HttpGet("{id}")]
        public async Task<ActionResult<ReportScheduleApiModel>> GetById(
            string id,
            [FromQuery] bool includeDeleted = false)
        {
            if (string.IsNullOrWhiteSpace(id))
                return BadRequest("Id is required.");

            if (!Guid.TryParse(id, out Guid parsedId))
                return BadRequest("Invalid ID format");

            try
            {
                var reportSchedule = (await _reportScheduledManager
                        .FindAsync(x => x.Id == parsedId &&
                                        (includeDeleted || !x.IsDeleted.HasValue || x.IsDeleted == false)))
                    .FirstOrDefault();

                if (reportSchedule == null)
                    return NotFound();

                return Ok(reportSchedule.ToApiModel());
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.GetItem, "GetById"), ex, "An exception occurred while attempting to get a Report Schedule record for Id {id}", HtmlInputSanitizer.Sanitize(id));

                throw;
            }
        }

        /// <summary>
        /// Returns scheduled reports for the given facility Id.
        /// An optional 'active' parameter is available to only return current active reports.
        /// An optional 'blocking' parameter filters to only reports that block facility deletion: the ones in progress.
        /// An optional 'includeDeleted' parameter is available to include soft-deleted reports.
        /// </summary>
        /// <param name="facilityId"></param>
        /// <param name="active"></param>
        /// <param name="blocking">
        /// When set to <c>true</c>, returns only report schedules with report status <c>Pending</c> whose end-of-period job has run
        /// � the statuses that indicate a report is actively in progress and would block a facility soft-delete.
        /// Defaults to <c>false</c>.
        /// </param>
        /// <param name="includeDeleted">
        /// When set to <c>true</c>, includes soft-deleted report schedules.
        /// Defaults to <c>false</c>.
        /// </param>
        [HttpGet("facilities/{facilityId}")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<ReportScheduleApiModel>))]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<List<ReportScheduleApiModel>>> GetByFacilityId(
            string facilityId,
            [FromQuery] bool? active = null,
            [FromQuery] bool blocking = false,
            [FromQuery] bool includeDeleted = false)
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                return BadRequest("FacilityId is required.");

            try
            {
                List<ReportScheduleModel>? reportSchedules;

                if (blocking)
                {
                    // Only reports in progress. A report still inside its reporting period is handled by
                    // deleting its Quartz job, and a finished one can be cleaned up.
                    reportSchedules = await _reportScheduledManager.FindAsync(
                        ReportScheduleFilters.InProgressForFacility(facilityId, includeDeleted));
                }
                else if (active == true)
                {
                    reportSchedules = await _reportScheduledManager.FindAsync(x =>
                        x.FacilityId == facilityId &&
                        !Shared.Application.Extensions.ScheduleStatusExtensions.TerminalStatuses.Contains(x.Status) &&
                        (includeDeleted || !x.IsDeleted.HasValue || x.IsDeleted == false));
                }
                else
                {
                    reportSchedules = await _reportScheduledManager.FindAsync(x =>
                        x.FacilityId == facilityId &&
                        (includeDeleted || !x.IsDeleted.HasValue || x.IsDeleted == false));
                }

                if (reportSchedules == null)
                    return NotFound();

                return Ok(reportSchedules.Select(s => s.ToApiModel()).ToList());
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.GetItem, "GetByFacilityId"), ex, "An exception occurred while attempting to get a Report Schedule record for Facility Id {id}", HtmlInputSanitizer.Sanitize(facilityId));

                throw;
            }
        }

        /// <summary>
        /// Soft deletes a single report schedule by its ID.
        /// </summary>
        /// <param name="id">The ID of the report schedule to soft delete.</param>
        /// <param name="allowInProgress">
        /// When true, allows soft-delete of an in-progress schedule: report status Pending with its
        /// end-of-period job already run. Used by Admin abort so pipeline work can be stopped and the
        /// schedule removed; the schedule's report status becomes Canceled. Defaults to false; a regular
        /// delete returns 409 for an in-progress report, and for one whose report status does not allow a
        /// clean-up (none recorded, or Canceled). A schedule that is cleaned up keeps its report status.
        /// </param>
        [HttpDelete("{id}")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SoftDelete(string id, [FromQuery] bool allowInProgress = false)
        {
            if (string.IsNullOrWhiteSpace(id))
                return BadRequest("Id is required.");

            if (!Guid.TryParse(id, out Guid parsedId))
                return BadRequest("Invalid ID format.");

            try
            {
                await _reportScheduledManager.SoftDeleteByReportTrackingIdAsync(parsedId, HttpContext.RequestAborted, allowInProgress);
                return NoContent();
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("not found"))
            {
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.UpdateItem, "SoftDelete"), ex, "Failed to soft delete report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.UpdateItem, "SoftDelete"), ex, "An exception occurred while attempting to soft delete report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                throw;
            }
        }

        /// <summary>
        /// Restores a single soft-deleted report schedule by its ID.
        /// A schedule can be restored unless it was aborted: report status Canceled, or, for one aborted
        /// before Canceled was stored, Pending with its end-of-period job already run. A schedule with no
        /// report status is refused too. A refusal returns 409.
        /// </summary>
        /// <remarks>
        /// Restoring does not repopulate the resource cache. Data Acquisition removes a report's cached resources
        /// once the report delete has succeeded, so a restored report must re-acquire them.
        /// </remarks>
        /// <param name="id">The ID of the report schedule to restore.</param>
        [HttpPatch("{id}/restore")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Restore(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return BadRequest("Id is required.");

            if (!Guid.TryParse(id, out Guid parsedId))
                return BadRequest("Invalid ID format.");

            try
            {
                await _reportScheduledManager.RestoreByReportTrackingIdAsync(parsedId, HttpContext.RequestAborted);
                return NoContent();
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("not found"))
            {
                return NotFound(ex.Message);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains(ReportStatusRules.RestoreBlockedDetail)
                                                       || ex.Message.Contains(ReportStatusRules.RestoreNoStatusDetail))
            {
                _logger.LogWarning(new EventId(ReportConstants.LoggingIds.UpdateItem, "Restore"), "Refused to restore report schedule {Id}: {Detail}", HtmlInputSanitizer.Sanitize(id), HtmlInputSanitizer.Sanitize(ex.Message));
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.UpdateItem, "Restore"), ex, "An exception occurred while attempting to restore report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                throw;
            }
        }

        /// <summary>
        /// Sets the deleted status for all report schedules associated with a facility.
        /// </summary>
        /// <remarks>
        /// Report does not hold resource cache entries. Data Acquisition removes a facility's cached resources once
        /// the whole facility delete has succeeded, and restoring (<c>deleted=false</c>) never repopulates them.
        /// </remarks>
        /// <param name="facilityId">
        /// The unique identifier of the facility.
        /// </param>
        /// <param name="deleted">
        /// When set to <c>true</c>, marks all report schedules for the facility as deleted. This is a soft delete,
        /// like cleaning up a report: it is refused with 409, and nothing is changed, while a report of the
        /// facility is in progress (report status Pending with its end-of-period job run) or has no report status.
        /// When set to <c>false</c>, restores the facility's deleted report schedules, except aborted ones
        /// (Canceled, or Pending with the end-of-period job run) and ones with no report status.
        /// </param>
        /// <param name="allowInProgress">
        /// Only with <c>deleted=true</c>. When set, reports in progress are deleted as well and stored as
        /// Canceled, which is an abort. Meant for tearing down a facility whose pipeline has already been stopped.
        /// </param>
        /// <returns>
        /// Returns <see cref="StatusCodes.Status204NoContent"/> when the operation completes successfully.
        /// </returns>
        [HttpPatch("facility/{facilityId}/status")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> SetReportsDeletedStatusForFacility(
            string facilityId,
            [FromQuery] bool deleted,
            [FromQuery] bool allowInProgress = false,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await _reportScheduledManager.UpdateReportsDeletedStatusForFacility(facilityId, deleted, cancellationToken, allowInProgress);
                return NoContent();
            }
            catch (FacilityReportsDeleteRefusedException ex)
            {
                _logger.LogWarning(new EventId(ReportConstants.LoggingIds.UpdateItem, "SetReportsDeletedStatusForFacility"), ex,
                    "Refused to soft delete the report schedules of facility {FacilityId}", HtmlInputSanitizer.Sanitize(facilityId));
                return Problem(detail: ex.Message, statusCode: StatusCodes.Status409Conflict);
            }
        }

        /// <summary>
        /// Returns paged scheduled reports with optional filters
        /// </summary>
        /// <param name="facilityId">Optional facility ID filter</param>
        /// <param name="frequency">Optional frequency filter</param>
        /// <param name="reportType">Optional report type filter</param>
        /// <param name="reportStartDate">Optional report start date filter (inclusive)</param>
        /// <param name="reportEndDate">Optional report end date filter (inclusive)</param>
        /// <param name="status">Optional status filter � supports multiple values (e.g. status=New&amp;status=Submitted)</param>
        /// <param name="reportStatus">
        /// Optional report status filter (Pending, Completed, CompletedNotSubmitted, Failure, Canceled). Supports
        /// multiple values (e.g. reportStatus=Pending&amp;reportStatus=Failure). A report with no report status
        /// recorded matches none of them.
        /// </param>
        /// <param name="endOfReportPeriodJobHasRun">Optional end of report period job flag filter</param>
        /// <param name="includeDeleted">Optional include deleted filter</param>
        /// <param name="sortBy">
        /// Optional sort field: "CreateDate", "FacilityId", "ReportStartDate", "ReportEndDate", "Status",
        /// "ReportStatus" or "StuckSince". "StuckSince" orders by the date each report became stuck, or would become stuck if it
        /// never finished, so use it with <paramref name="stuck"/>.
        /// </param>
        /// <param name="sortOrder">Optional sort order (Ascending or Descending)</param>
        /// <param name="pageSize">Number of records per page (default: 10)</param>
        /// <param name="pageNumber">Page number (default: 1)</param>
        /// <param name="stuck">
        /// When true, returns only stuck reports: not finished, not soft-deleted (whatever
        /// <paramref name="includeDeleted"/> says), and past Report:StuckReportThreshold. Not finished means a
        /// report status of Pending. For an ad hoc report the threshold runs from the creation date; for any
        /// other report it runs from the later of the reporting period end and the creation date. Each record's
        /// <c>stuckSince</c> is filled either way.
        /// </param>
        [HttpGet("search")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PagedConfigModel<ReportScheduleApiModel>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<PagedConfigModel<ReportScheduleApiModel>>> Search(
            string? facilityId = null,
            Frequency? frequency = null,
            string? reportType = null,
            DateTime? reportStartDate = null,
            DateTime? reportEndDate = null,
            [FromQuery] List<ScheduleStatus>? status = null,
            bool? endOfReportPeriodJobHasRun = null,
            bool includeDeleted = false,
            string? sortBy = null,
            SortOrder? sortOrder = null,
            int pageSize = 10,
            int pageNumber = 1,
            DateOnly? createDate = null,
            string? id = null,
            bool stuck = false,
            [FromQuery] List<LifecycleReportStatus>? reportStatus = null)
        {
            try
            {
                // Read once, so the filter and each record's stuck date agree on what "now" is.
                var now = _timeProvider.GetUtcNow();
                var threshold = _stuckReportSettings.Threshold;

                if (pageSize < 1 || pageSize > 100)
                {
                    pageSize = 10;
                }

                if (pageNumber < 1)
                {
                    pageNumber = 1;
                }

                Guid? parsedId = null;
                if (!string.IsNullOrWhiteSpace(id) && Guid.TryParse(id, out var guidId))
                    parsedId = guidId;

                var result = await _reportScheduledManager.SearchAsync(
                    facilityId,
                    frequency,
                    reportType,
                    reportStartDate,
                    reportEndDate,
                    statuses: status?.ToArray(),
                    endOfReportPeriodJobHasRun,
                    includeDeleted,
                    sortBy,
                    sortOrder,
                    pageSize,
                    pageNumber,
                    cancellationToken: HttpContext.RequestAborted,
                    createDate: createDate,
                    id: parsedId,
                    stuckBefore: stuck ? StuckReportRule.Cutoff(now, threshold) : null,
                    reportStatuses: reportStatus?.ToArray());

                Response.Headers.Append("X-Pagination", JsonSerializer.Serialize(result.Metadata));

                var apiResult = new PagedConfigModel<ReportScheduleApiModel>(
                    result.Records.Select(s =>
                    {
                        var apiModel = s.ToApiModel();
                        apiModel.StuckSince = StuckReportRule.StuckSince(
                            s.ReportStatus, s.IsDeleted, s.AdHocType.HasValue, s.CreateDate, s.ReportEndDate, threshold, now);
                        return apiModel;
                    }).ToList(),
                    result.Metadata);

                return Ok(apiResult);
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.SearchPerformed, "Search"), ex,
                    "An exception occurred while attempting to search Report Schedule records");

                throw;
            }
        }

        /// <summary>
        /// Status totals and reports created per UTC day. The facility set, when present, is a POST body.
        /// </summary>
        [HttpPost("counts")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(ReportActivityCounts))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<ReportActivityCounts>> Counts(
            [FromBody] ReportActivityCountRequest? request,
            CancellationToken cancellationToken)
        {
            request ??= new ReportActivityCountRequest();
            if (!AggregateCountLimits.TryDays(request.Days, out var daysError))
                return BadRequest(daysError);

            if (request.FacilityIds is not null && request.ExcludeFacilityIds is not null)
                return BadRequest("Provide facilityIds or excludeFacilityIds, not both.");

            if (!AggregateCountLimits.TryFacilityIds(request.FacilityIds, out var include, out var includeError))
                return BadRequest(includeError);
            if (!AggregateCountLimits.TryFacilityIds(request.ExcludeFacilityIds, out var exclude, out var excludeError))
                return BadRequest(excludeError);

            try
            {
                var counts = await _reportScheduledManager.GetActivityCountsAsync(
                    request.Days,
                    DateTime.UtcNow,
                    include,
                    exclude,
                    cancellationToken);
                return Ok(counts);
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.SearchPerformed, "Counts"), ex,
                    "An exception occurred while counting report schedules");
                throw;
            }
        }

        /// <summary>
        /// Lists report summaries. Each summary's <c>status</c> is the report status the report reached
        /// (Pending, Completed, CompletedNotSubmitted, Failure, Canceled), whether or not it is deleted, with
        /// <c>isDeleted</c> saying whether it is. Canceled means the report was aborted while in progress.
        /// </summary>
        /// <param name="facilityId">Optional facility ID filter</param>
        /// <param name="status">
        /// Optional report status filter. A deleted report is matched on the status it reached, so Canceled
        /// returns aborted reports only. A report with no report status recorded matches no value.
        /// </param>
        /// <param name="sortBy">
        /// Optional sort field: "FacilityId", "ReportStartDate", "ReportEndDate", "ReportType", "Status",
        /// "PatientCount", "InitialPopulationCount" or "LastUpdatedDate" (the default, newest first).
        /// </param>
        /// <param name="sortOrder">Optional sort order (Ascending or Descending)</param>
        /// <param name="pageSize">Number of records per page (default: 10, at most 100)</param>
        /// <param name="pageNumber">Page number (default: 1)</param>
        /// <param name="cancellationToken">Cancels the request</param>
        [HttpGet("summaries")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PagedConfigModel<ReportSummaryApiModel>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<PagedConfigModel<ReportSummaryApiModel>>> GetReportSummaries(
            string? facilityId = null,
            LifecycleReportStatus? status = null,
            string? sortBy = null,
            SortOrder? sortOrder = null,
            int pageSize = 10,
            int pageNumber = 1,
            CancellationToken cancellationToken = default)
        {
            if (pageSize < 1 || pageSize > 100)
                pageSize = 10;

            if (pageNumber < 1)
                pageNumber = 1;

            facilityId = facilityId is null ? null : HtmlInputSanitizer.Sanitize(facilityId);
            sortBy = sortBy is null ? null : HtmlInputSanitizer.Sanitize(sortBy);

            var result = await _reportScheduledManager.GetReportSummaries(
                facilityId,
                status,
                sortBy,
                sortOrder,
                pageSize,
                pageNumber,
                cancellationToken);

            Response.Headers.Append("X-Pagination", JsonSerializer.Serialize(result.Metadata));
            return Ok(result);
        }

        [HttpGet("{reportScheduleId}/summary")]
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(ReportSummaryApiModel))]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<ActionResult<ReportSummaryApiModel>> GetReportSummary(
            string reportScheduleId,
            CancellationToken cancellationToken = default)
        {
            var result = await _reportScheduledManager.GetReportSummary(
                reportScheduleId,
                cancellationToken);

            return result == null ? NotFound() : Ok(result);
        }

        /// <summary>
        /// Generates the report manifest on demand and returns it. Nothing is uploaded to blob
        /// storage and nothing is submitted. Unlike the scheduled manifest, this does not wait for
        /// every patient to finish: a patient still in a non-terminal status is included as it
        /// stands and flagged with an <c>incomplete</c> warning in the manifest's OperationOutcome.
        /// Each call creates new resource ids and timestamps, so two downloads never match exactly.
        /// </summary>
        /// <param name="id">The report schedule id.</param>
        /// <param name="format">
        /// <c>ndjson</c> (the default) returns one resource per line as <c>application/x-ndjson</c>,
        /// serialized exactly like the uploaded manifest.ndjson. <c>json</c> returns a FHIR
        /// <c>collection</c> Bundle as <c>application/fhir+json</c>.
        /// </param>
        /// <param name="force">
        /// Generate even though the reporting period has not closed. The census may still change,
        /// and the OperationOutcome carries a warning saying so. Without it such a request gets 409.
        /// </param>
        [HttpGet("{id}/manifest")]
        [ProducesResponseType(typeof(string), StatusCodes.Status200OK, FhirNdjsonWriter.ContentType)]
        [ProducesResponseType(typeof(object), StatusCodes.Status200OK, FhirJsonContentType)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status404NotFound)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status500InternalServerError)]
        [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status502BadGateway)]
        public async Task<IActionResult> GetManifest(
            string id,
            [FromQuery] string? format = null,
            [FromQuery] bool force = false)
        {
            if (!Guid.TryParse(id, out Guid parsedId))
                return BadRequest("Invalid Id format");

            var sanitizedFormat = string.IsNullOrWhiteSpace(format)
                ? ManifestFormatNdjson
                : HtmlInputSanitizer.Sanitize(format).Trim().ToLowerInvariant();

            if (sanitizedFormat != ManifestFormatNdjson && sanitizedFormat != ManifestFormatJson)
                return BadRequest($"Unsupported format. Use '{ManifestFormatNdjson}' or '{ManifestFormatJson}'.");

            var cancellationToken = HttpContext.RequestAborted;

            var schedule = (await _reportScheduledManager.FindAsync(
                    x => x.Id == parsedId && (!x.IsDeleted.HasValue || x.IsDeleted == false),
                    cancellationToken))
                .FirstOrDefault();

            if (schedule == null)
                return NotFound();

            if (!schedule.EndOfReportPeriodJobHasRun && !force)
            {
                return Problem(
                    detail: "The reporting period has not closed, so the patient census may still change. Pass force=true to generate the manifest anyway.",
                    statusCode: StatusCodes.Status409Conflict);
            }

            List<Hl7.Fhir.Model.Resource> resources;
            try
            {
                resources = await _reportManifestProducer.Generate(schedule, ManifestGenerationMode.AdHoc, cancellationToken);
            }
            catch (FacilityConfigNotFoundException ex)
            {
                _logger.LogWarning(new EventId(ReportConstants.LoggingIds.GetItem, "GetManifest"), ex,
                    "No facility config for report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                return Problem(detail: "The schedule's facility has no configuration in Tenant.",
                    statusCode: StatusCodes.Status409Conflict);
            }
            catch (TenantUnavailableException ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.GetItem, "GetManifest"), ex,
                    "Tenant could not be reached while generating the manifest for report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                return Problem(detail: "The facility configuration could not be retrieved from Tenant.",
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (DataAcquisitionUnavailableException ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.GetItem, "GetManifest"), ex,
                    "Data acquisition summary could not be retrieved while generating the manifest for report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                return Problem(detail: "The data acquisition summary could not be retrieved.",
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(new EventId(ReportConstants.LoggingIds.GetItem, "GetManifest"), ex,
                    "An exception occurred while generating the manifest for report schedule {Id}", HtmlInputSanitizer.Sanitize(id));
                throw;
            }

            var incompleteCount = resources.OfType<Hl7.Fhir.Model.OperationOutcome>()
                .SelectMany(o => o.Issue)
                .Count(i => i.Code == Hl7.Fhir.Model.OperationOutcome.IssueType.Incomplete);

            _logger.LogInformation(new EventId(ReportConstants.LoggingIds.GetItem, "GetManifest"),
                "Ad-hoc manifest generated (Facility = {FacilityId}, ReportScheduleId = {ReportScheduleId}, Format = {Format}, IncompleteEntries = {IncompleteEntries}, Forced = {Forced})",
                schedule.FacilityId.SanitizeForLog(), schedule.Id.SanitizeForLog(), sanitizedFormat, incompleteCount,
                force && !schedule.EndOfReportPeriodJobHasRun);

            if (sanitizedFormat == ManifestFormatJson)
            {
                Response.ContentType = FhirJsonContentType;
                await JsonSerializer.SerializeAsync(Response.Body, ReportManifestProducer.ToBundle(resources),
                    LinkFhirSerializerOptions.ForFhirLenientSerialization, cancellationToken);
            }
            else
            {
                Response.ContentType = FhirNdjsonWriter.ContentType;
                await FhirNdjsonWriter.WriteAsync(Response.Body, resources, cancellationToken);
            }

            return new EmptyResult();
        }

        private const string ManifestFormatNdjson = "ndjson";
        private const string ManifestFormatJson = "json";
        private const string FhirJsonContentType = "application/fhir+json";
    }
}