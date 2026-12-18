using Confluent.Kafka;
using LantanaGroup.Link.DMRP.Api;
using LantanaGroup.Link.DMRP.Business;
using LantanaGroup.Link.DMRP.Models.Exceptions;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Extensions;
using LantanaGroup.Link.Shared.Application.Interfaces;
using LantanaGroup.Link.Shared.Application.Interfaces.Services.Security.Token;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using LantanaGroup.Link.Shared.Application.Models.Kafka;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Tenant;
using LantanaGroup.Link.Shared.Application.Services.Security;
using LantanaGroup.Link.Shared.Application.Utilities;
using LantanaGroup.Link.Shared.Settings;
using LantanaGroup.Link.Tenant.Business.Managers;
using LantanaGroup.Link.Tenant.Business.Models;
using LantanaGroup.Link.Tenant.Business.Queries;
using LantanaGroup.Link.Tenant.Extensions;
using LantanaGroup.Link.Tenant.Models;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using OpenTelemetry.Trace;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using static LantanaGroup.Link.Shared.Application.Extensions.Security.BackendAuthenticationServiceExtension;

namespace LantanaGroup.Link.Tenant.Controllers
{
    [Route("api/[controller]")]
    [Authorize(Policy = PolicyNames.IsLinkAdmin)]
    [ApiController]
    public class FacilityController : ControllerBase
    {
        private readonly IFacilityManager _facilityManager;
        private readonly IFacilityQueries _facilityQueries;

        /// <summary>
        /// The facility operations that change state. Resolved rather than called directly on the
        /// manager so the DMRP module can decorate them when it is enabled.
        /// </summary>
        private readonly IFacilityOperations _facilityOperations;

        private readonly ILogger<FacilityController> _logger;

        private readonly IKafkaProducerFactory<string, GenerateReportValue> _adHocKafkaProducerFactory;
        private readonly IHttpClientFactory _httpClient;
        private readonly ServiceRegistry _serviceRegistry;
        private readonly IOptions<LinkTokenServiceSettings> _linkTokenServiceConfig;
        private readonly ICreateSystemToken _createSystemToken;
        private readonly IOptions<LinkBearerServiceOptions> _linkBearerServiceOptions;

        public FacilityController(ILogger<FacilityController> logger,
            IFacilityManager facilityManager,
            IFacilityQueries facilityQueries,
            IFacilityOperations facilityOperations,
            IKafkaProducerFactory<string, GenerateReportValue> adHocKafkaProducerFactory,
            IOptions<ServiceRegistry> serviceRegistry,
            IHttpClientFactory httpClient,
            IOptions<LinkTokenServiceSettings> linkTokenServiceConfig,
            ICreateSystemToken createSystemToken,
            IOptions<LinkBearerServiceOptions> linkBearerServiceOptions)
        {
            _facilityManager = facilityManager;
            _facilityQueries = facilityQueries;
            _facilityOperations = facilityOperations ?? throw new ArgumentNullException(nameof(facilityOperations));
            _logger = logger;

            _adHocKafkaProducerFactory = adHocKafkaProducerFactory;
            _serviceRegistry = serviceRegistry?.Value ?? throw new ArgumentNullException(nameof(serviceRegistry));
            _httpClient = httpClient;
            _linkTokenServiceConfig = linkTokenServiceConfig ?? throw new ArgumentNullException(nameof(linkTokenServiceConfig));
            _createSystemToken = createSystemToken ?? throw new ArgumentNullException(nameof(createSystemToken));
            _linkBearerServiceOptions = linkBearerServiceOptions ?? throw new ArgumentNullException(nameof(linkBearerServiceOptions));
        }

        /// <summary>
        /// The request's audit context. Null when the controller is constructed directly, outside a
        /// request.
        /// </summary>
        private IAuditContext? Audit => HttpContext?.RequestServices?.GetService<IAuditContext>();

        /// <summary>
        /// A problem response carrying an explicit type, so the same status always answers with the
        /// same one rather than depending on the framework's client-error mapping.
        /// </summary>
        /// <remarks>
        /// Every client error answers through these rather than through <c>BadRequest</c> or
        /// <c>NotFound</c>. Those take the message as a bare <c>string</c>, which the client-error
        /// mapping does not convert, so it leaves as <c>text/plain</c> with no type, title or
        /// traceId - the shape callers were being given before.
        /// <para>
        /// Validation messages are assembled as fragments and are also read from logs, so they
        /// arrive with a trailing newline or without a terminating period. <c>detail</c> is prose,
        /// so it is tidied here rather than at every throw site.
        /// </para>
        /// </remarks>
        private ObjectResult TenantProblem(HttpStatusCode statusCode, string title, string type, string detail)
        {
            var sentence = detail?.Trim() ?? string.Empty;

            if (sentence.Length > 0 && !sentence.EndsWith('.') && !sentence.EndsWith('?') && !sentence.EndsWith('!'))
            {
                sentence += ".";
            }

            return Problem(detail: sentence, statusCode: (int)statusCode, title: title, type: type);
        }

        /// <summary>Client input failed validation. RFC 9110 section 15.5.1.</summary>
        private ObjectResult BadRequestProblem(string detail) => TenantProblem(
            HttpStatusCode.BadRequest, "Bad Request", TenantProblemTypes.BadRequest, detail);

        /// <summary>The requested facility or report does not exist. RFC 9110 section 15.5.5.</summary>
        private ObjectResult NotFoundProblem(string detail) => TenantProblem(
            HttpStatusCode.NotFound, "Not Found", TenantProblemTypes.NotFound, detail);

        /// <summary>The resource exists, but its state does not allow the request. RFC 9110 section 15.5.10.</summary>
        private ObjectResult ConflictProblem(string detail) => TenantProblem(
            HttpStatusCode.Conflict, "Conflict", TenantProblemTypes.Conflict, detail);

        /// <summary>
        /// Get facilities
        /// </summary>
        /// <param name="cancellationToken"></param>
        /// <param name="facilityId"></param>
        /// <param name="facilityName"></param>
        /// <param name="timeZone"></param>
        /// <param name="vendorId">
        /// Only facilities of this vendor. Sent as <c>vendor.id</c>, the name the Admin UI uses. It is
        /// bound by name from the query string on purpose: a complex parameter on an
        /// <c>[ApiController]</c> action is read from the request body, which a GET does not have, so
        /// the filter was silently skipped.
        /// </param>
        /// <param name="sortBy"></param>
        /// <param name="sortOrder"></param>
        /// <param name="pageSize"></param>
        /// <param name="pageNumber"></param>
        /// <param name="includeDeleted"></param>
        /// <param name="isTest"></param>
        /// <returns>The matching page. A search that matches nothing answers 200 with no records.</returns>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PagedConfigModel<FacilityModel>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpGet(Name = "GetFacilities")]
        public async Task<ActionResult<PagedConfigModel<FacilityModel>>> GetFacilities(string? facilityId,
            string? facilityName, string? timeZone, [FromQuery(Name = "vendor.id")] Guid? vendorId,
            string? sortBy, SortOrder? sortOrder,
            int pageSize = 10, int pageNumber = 1, bool includeDeleted = false, bool? isTest = null,
            CancellationToken cancellationToken = default)
        {
            facilityId = facilityId?.Sanitize();
            facilityName = facilityName?.Sanitize();
            timeZone = timeZone?.Sanitize();
            sortBy = sortBy?.Sanitize();

            if (pageNumber < 1)
            {
                pageNumber = 1;
            }

            pageSize = FacilityPageSize.Clamp(pageSize);

            if (string.IsNullOrEmpty(sortBy)
                && string.IsNullOrEmpty(facilityId)
                && string.IsNullOrEmpty(facilityName))
            {
                sortBy = "FacilityId";
            }

            sortOrder ??= SortOrder.Ascending;

            using Activity? activity = ServiceActivitySource.Instance.StartActivity("Get Facilities");

            var searchModel = new FacilitySearchModel
            {
                FacilityId = facilityId,
                FacilityName = facilityName,
                // facilityName carries whatever the user typed into the search box, so match it
                // as a fragment of either the name or the id — the same way the autocomplete
                // endpoint below does. Without this the two disagreed: the dropdown offered a
                // facility that the table underneath reported as "not found".
                PartialMatch = true,
                TimeZone = timeZone,
                Vendor = vendorId is Guid id ? new VendorModel { Id = id } : null,
                IsTest = isTest
            };
            var pagedFacilityConfigModelDto = await _facilityQueries.PagedSearchAsync(searchModel, sortBy, sortOrder.Value, pageSize, pageNumber, includeDeleted, cancellationToken);

            // An empty page is still a page: the caller needs the metadata to render paging.
            return Ok(pagedFacilityConfigModelDto);
        }

        /// <summary>
        /// Get a list of all facilities
        /// </summary>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(Dictionary<string, string>))]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpGet("list")]
        public async Task<IActionResult> GetFacilityList([FromQuery] string? search, bool includeDeleted = false)
        {
            try
            {
                FacilitySearchModel searchModel = new FacilitySearchModel();
                if (!string.IsNullOrEmpty(search))
                {
                    searchModel.FacilityName = search;
                    searchModel.PartialMatch = true;
                    if (!includeDeleted)
                    {
                        searchModel.IsDeleted = false;
                    }
                }

                var facilities = await _facilityQueries.SearchAsync(searchModel, HttpContext.RequestAborted, includeDeleted);

                if ((facilities?.Count ?? 0) == 0)
                {
                    return NoContent();
                }

                var facilityList = facilities
                    .Where(f => f.FacilityName != null)
                    .ToDictionary(f => f.FacilityId, f => f.FacilityName);

                return Ok(facilityList);
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
                Activity.Current?.AddException(ex);
                _logger.LogError(ex, "Exception Encountered in FacilityController.GetFacilityList");
                return Problem("An error occurred while getting all facilities", null, 500);
            }
        }

        /// <summary>
        /// Facility id, name, and whether it is a test facility. One payload for a facility page.
        /// </summary>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<FacilitySummary>))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpGet("summaries")]
        public async Task<IActionResult> GetFacilitySummaries([FromQuery] string? search, bool includeDeleted = false, CancellationToken cancellationToken = default)
        {
            search = search?.Sanitize();
            try
            {
                var summaries = await _facilityQueries.SummariesAsync(search, includeDeleted, cancellationToken);
                return Ok(summaries);
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
                Activity.Current?.AddException(ex);
                _logger.LogError(ex, "Exception Encountered in FacilityController.GetFacilitySummaries");
                return Problem("An error occurred while getting facilities", null, 500);
            }
        }

        /// <summary>
        /// Per-page facility lookup for a set of facility ids: test flag, NHSN org id, and name.
        /// Callers stamp a page they already loaded.
        /// </summary>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(List<FacilityFlag>))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPost("flags")]
        public async Task<IActionResult> FacilityFlags([FromBody] FacilityFlagRequest? request, CancellationToken cancellationToken)
        {
            if (!AggregateCountLimits.TryFacilityIds(request?.FacilityIds, out var ids, out var error))
                return BadRequest(error);

            try
            {
                var flags = await _facilityQueries.FlagsAsync(ids ?? [], cancellationToken);
                return Ok(flags);
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
                Activity.Current?.AddException(ex);
                _logger.LogError(ex, "Exception Encountered in FacilityController.FacilityFlags");
                return Problem("An error occurred while reading facility flags", null, 500);
            }
        }

        /// <summary>
        /// Counts facilities. An optional id set reports how many of those ids exist.
        /// </summary>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(FacilityCounts))]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPost("counts")]
        public async Task<IActionResult> CountFacilities(
            [FromBody] FacilityCountRequest? request,
            CancellationToken cancellationToken)
        {
            if (!AggregateCountLimits.TryFacilityIds(request?.FacilityIds, out var ids, out var error))
                return BadRequest(error);

            try
            {
                var counts = await _facilityQueries.CountAsync(ids, cancellationToken);
                return Ok(counts);
            }
            catch (Exception ex)
            {
                Activity.Current?.SetStatus(ActivityStatusCode.Error, ex.Message);
                Activity.Current?.AddException(ex);
                _logger.LogError(ex, "Exception encountered in FacilityController.CountFacilities");
                return Problem("An error occurred while counting facilities", null, 500);
            }
        }

        /// <summary>
        /// Creates a facility configuration.
        /// </summary>
        /// <param name="newFacility"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(FacilityModel))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status502BadGateway, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPost]
        [Auditable(AuditEventType.Create, "Facility")]
        public async Task<IActionResult> StoreFacility(FacilityModel newFacility, CancellationToken cancellationToken)
        {
            if (newFacility == null)
            {
                return BadRequestProblem("A facility must be supplied.");
            }

            if (newFacility.FacilityId == null)
            {
                return BadRequestProblem("Facility ID is required.");
            }

            if (newFacility.FacilityName == null)
            {
                return BadRequestProblem("Facility name is required.");
            }

            // Checked before the facility operations run, because with DMRP enabled they act on the org id
            // (syncing DMRP, writing the mock) before the manager's own validation.
            var nhsnOrgIdProblem = await _facilityManager.FindNhsnOrgIdProblemAsync(null,
                                                                                    newFacility.FacilityId,
                                                                                    newFacility.NhsnOrgId,
                                                                                    cancellationToken);
            if (nhsnOrgIdProblem is not null)
            {
                return BadRequestProblem(nhsnOrgIdProblem);
            }

            try
            {
                await _facilityOperations.CreateAsync(newFacility, cancellationToken);
            }
            catch (ScheduledReportsNotAcceptedException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (DmrpApiException ex)
            {
                return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway, title: "DMRP could not be reached");
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception Encountered in FacilityController.StoreFacility");
                return Problem("An error occurred while creating the facility", null, 500);
            }

            var facilityConfigDto = await _facilityQueries.GetAsync(newFacility.FacilityId, null, cancellationToken);

            //the facility is the record here, and this route carries no id at all.
            if (Audit is { } audit)
            {
                audit.FacilityId = facilityConfigDto.FacilityId;
                audit.RecordId = facilityConfigDto.FacilityId;
            }

            return Created($"/api/Facility/{facilityConfigDto.FacilityId}", facilityConfigDto);
        }

        /// <summary>
        /// Gets a facility configuration by facilityId.
        /// </summary>
        /// <param name="facilityId"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(FacilityModel))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpGet("{facilityId}")]
        public async Task<IActionResult> GetFacility(string facilityId, CancellationToken cancellationToken)
        {
            facilityId = facilityId?.Sanitize();

            FacilityModel? facilityConfigModel;

            try
            {
                facilityConfigModel = await _facilityQueries.GetAsync(facilityId, null, cancellationToken);
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception Encountered in FacilityController.GetFacility");
                return Problem("An error occurred while getting the facility", null, 500);
            }

            if (facilityConfigModel == null)
            {
                return NotFoundProblem($"Facility with Id: {facilityId} Not Found");
            }

            return Ok(facilityConfigModel);
        }

        /// <summary>
        /// Updates a facility configuration.
        /// </summary>
        /// <remarks>
        /// Leaving <c>nhsnOrgId</c> out of the body keeps the facility's NHSN Org ID. Send null or an empty
        /// string to clear it.
        /// </remarks>
        /// <param name="facilityId"></param>
        /// <param name="facilityConfig"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(FacilityModel))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status502BadGateway, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPut("{facilityId}")]
        [Auditable(AuditEventType.Update, "Facility", RecordIdRouteKey = "facilityId")]
        public async Task<ActionResult<FacilityModel>> PutFacility(string facilityId, FacilityModel facilityConfig, CancellationToken cancellationToken)
        {
            facilityId = facilityId.Sanitize();

            // Rejected up front: with DMRP enabled the facility operations act on the body's facility id
            // before the manager's own "cannot change the FacilityId" check runs.
            if (!string.IsNullOrEmpty(facilityConfig.FacilityId) &&
                !string.Equals(facilityConfig.FacilityId, facilityId, StringComparison.Ordinal))
            {
                return BadRequestProblem("The facility id in the request body must match the one in the URL.");
            }

            FacilityModel? existingModel;

            try
            {
                existingModel = await _facilityQueries.GetAsync(facilityId, null, cancellationToken);
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception Encountered in FacilityController.PutFacility");
                return Problem("An error occurred while getting the facility", null, 500);
            }

            if (existingModel == null)
            {
                return NotFoundProblem($"Facility with Id: {facilityId} Not Found");
            }

            // Filled in before anything reads it: the check below and DMRP both act on the org id the
            // facility will have once saved.
            if (!facilityConfig.IsNhsnOrgIdSpecified)
            {
                facilityConfig.NhsnOrgId = existingModel.NhsnOrgId;
            }

            // Checked before the facility operations run; see StoreFacility.
            var nhsnOrgIdProblem = await _facilityManager.FindNhsnOrgIdProblemAsync(existingModel.Id,
                                                                                    existingModel.FacilityId,
                                                                                    facilityConfig.NhsnOrgId,
                                                                                    cancellationToken);
            if (nhsnOrgIdProblem is not null)
            {
                return BadRequestProblem(nhsnOrgIdProblem);
            }

            try
            {
                await _facilityOperations.UpdateAsync(existingModel, facilityConfig, cancellationToken);
            }
            catch (ScheduledReportsNotAcceptedException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (DmrpApiException ex)
            {
                return Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway, title: "DMRP could not be reached");
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception Encountered in FacilityController.PutFacility");
                return Problem("An error occurred while updating the facility", null, 500);
            }

            var facilityConfigDto = await _facilityQueries.GetAsync(facilityId, null, cancellationToken);

            return Ok(facilityConfigDto);
        }

        /// <summary>
        /// Deletes a facility configuration.
        /// </summary>
        /// <param name="facilityId"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpDelete("{facilityId}")]
        [Auditable(AuditEventType.Delete, "Facility", RecordIdRouteKey = "facilityId")]
        public async Task<IActionResult> DeleteFacility(string facilityId, CancellationToken cancellationToken)
        {
            facilityId = facilityId?.Sanitize();

            var existingModel = await _facilityQueries.GetAsync(facilityId, null, cancellationToken);

            if (existingModel == null)
            {
                return NotFoundProblem($"Facility with Id: {facilityId} Not Found");
            }

            try
            {
                await _facilityOperations.DeleteAsync(facilityId, cancellationToken);
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception Encountered in FacilityController.DeleteFacility");
                return Problem("An error occurred while deleting the facility", null, 500);
            }

            return NoContent();
        }

        [HttpDelete("softDelete/{facilityId}")]
        [Auditable(AuditEventType.SoftDelete, "Facility", RecordIdRouteKey = "facilityId")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> SoftDeleteFacility(string facilityId, CancellationToken cancellationToken)
        {
            facilityId = facilityId?.Sanitize();

            var existingModel = await _facilityQueries.GetAsync(facilityId, null, cancellationToken, includeDeleted: true);
            if (existingModel == null)
                return NotFoundProblem($"Facility with Id: {facilityId} Not Found");

            try
            {
                await _facilityOperations.SoftDeleteAsync(facilityId, cancellationToken);
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception encountered in FacilityController.SoftDeleteFacility");
                return Problem("An error occurred while soft deleting the facility", null, 500);
            }

            return NoContent();
        }

        /// <summary>
        /// Restores a soft-deleted facility configuration.
        /// </summary>
        /// <param name="facilityId"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        [HttpPatch("restore/{facilityId}")]
        [Auditable(AuditEventType.Restore, "Facility", RecordIdRouteKey = "facilityId")]
        [ProducesResponseType(StatusCodes.Status204NoContent)]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> RestoreFacility(string facilityId, CancellationToken cancellationToken)
        {
            facilityId = facilityId?.Sanitize();

            var existingModel = await _facilityQueries.GetAsync(facilityId, null, cancellationToken, includeDeleted: true);
            if (existingModel == null)
                return NotFoundProblem($"Facility with Id: {facilityId} Not Found");

            try
            {
                await _facilityOperations.RestoreAsync(existingModel, cancellationToken);
            }
            catch (ApplicationException ex)
            {
                return BadRequestProblem(ex.Message);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception encountered in FacilityController.RestoreFacility");
                return Problem("An error occurred while restoring the facility", null, 500);
            }

            return NoContent();
        }

        /// <summary>
        /// Generate
        /// </summary>
        /// <param name="facilityId"></param>
        /// <param name="request"></param>
        /// <returns></returns>
        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(GenerateAdhocReportResponse))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPost("{facilityId}/AdHocReport")]
        public async Task<ActionResult<GenerateAdhocReportResponse>> GenerateAdHocReport(string facilityId, AdHocReportRequest request)
        {
            if (string.IsNullOrWhiteSpace(facilityId))
            {
                return BadRequestProblem("FacilityId must be provided.");
            }

            if (await _facilityQueries.GetAsync(facilityId, null, CancellationToken.None) == null)
            {
                return NotFoundProblem("Facility does not exist.");
            }

            if (request.ReportTypes == null || request.ReportTypes.Count == 0)
            {
                return BadRequestProblem("ReportTypes must be provided.");
            }

            if (request.StartDate == null || request.StartDate == DateTime.MinValue)
            {
                return BadRequestProblem("StartDate must be provided.");
            }

            if (request.EndDate == null || request.EndDate == DateTime.MinValue)
            {
                return BadRequestProblem("EndDate must be provided.");
            }

            if (request.EndDate <= request.StartDate)
            {
                return BadRequestProblem("EndDate must be after StartDate.");
            }

            var reportId = Guid.NewGuid();

            try
            {
                foreach (var rt in request.ReportTypes)
                {
                    //this will throw an ApplicationException if the Measure Definition does not exist.
                    await _facilityManager.MeasureDefinitionExists(rt);
                }

                var producerConfig = new ProducerConfig();

                using var producer = _adHocKafkaProducerFactory.CreateProducer(producerConfig);

                var startDate = new DateTime(
                    request.StartDate.Value.Year,
                    request.StartDate.Value.Month,
                    request.StartDate.Value.Day,
                    request.StartDate.Value.Hour,
                    request.StartDate.Value.Minute,
                    request.StartDate.Value.Second,
                    DateTimeKind.Utc
                );

                var endDate = new DateTime(
                    request.EndDate.Value.Year,
                    request.EndDate.Value.Month,
                    request.EndDate.Value.Day,
                    request.EndDate.Value.Hour,
                    request.EndDate.Value.Minute,
                    request.EndDate.Value.Second,
                    DateTimeKind.Utc
                );

                var message = new Message<string, GenerateReportValue>
                {
                    Key = facilityId,
                    Headers = CreateGenerateReportHeaders(request.MetricsMode),
                    Value = new GenerateReportValue
                    {
                        FacilityId = facilityId,
                        AdhocReportId = reportId,
                        StartDate = startDate,
                        EndDate = endDate,
                        ReportTypes = request.ReportTypes,
                        PatientIds = request.PatientIds,
                        BypassSubmission = request.BypassSubmission ?? false
                    },
                };

                await producer.ProduceAsync(KafkaTopic.GenerateReportRequested.ToString(), message,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception encountered in FacilityController.GenerateAdHocReport");
                return Problem("An internal server error occurred.", statusCode: 500);
            }

            return Ok(new GenerateAdhocReportResponse(reportId));
        }

        [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(GenerateAdhocReportResponse))]
        [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status409Conflict, Type = typeof(ProblemDetails))]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        [HttpPost("{facilityId}/RegenerateReport")]
        public async Task<ActionResult<GenerateAdhocReportResponse>> RegenerateReport(string facilityId, RegenerateReportRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(facilityId))
            {
                return BadRequestProblem("FacilityId must be provided.");
            }

            if (await _facilityQueries.GetAsync(facilityId, null, cancellationToken) == null)
            {
                return NotFoundProblem("Facility does not exist.");
            }

            if (string.IsNullOrEmpty(request.ReportId))
            {
                return BadRequestProblem("ReportId must be provided.");
            }

            var reportId = Guid.NewGuid();

            try
            {
                var httpClient = _httpClient.CreateClient();
                httpClient.Timeout = TimeSpan.FromSeconds(30);

                var baseUrl = new Uri(_serviceRegistry.ReportServiceApiUrl.TrimEnd('/') + "/schedules");

                var requestUrl = $"{baseUrl}/{HtmlInputSanitizer.SanitizeAndRemove(request.ReportId)}";

                if (!_linkBearerServiceOptions.Value.AllowAnonymous)
                {
                    //TODO: add method to get key that includes looking at redis for future use case
                    if (_linkTokenServiceConfig.Value.SigningKey is null) throw new Exception("Link Token Service Signing Key is missing.");

                    var token = await _createSystemToken.ExecuteAsync(_linkTokenServiceConfig.Value.SigningKey, 2);
                    httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                // The 30 seconds bound the calls to Report. The caller's token is linked in, so a caller who has
                // gone stops the lookup too, and nothing is produced for them.
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(TimeSpan.FromSeconds(30));
                var response = await httpClient.GetAsync(requestUrl, cts.Token);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return NotFoundProblem($"Report schedule {request.ReportId} not found.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new Exception(
                        $"Report Service Call unsuccessful: StatusCode: {response.StatusCode} | Response: {await response.Content.ReadAsStringAsync(cts.Token)} | Query URL: {requestUrl}");
                }

                // A rerun reads the resources a retention cleanup deletes, so it is refused once the report is
                // pending deletion or scrubbed. A schedule that carries no status has never been in a cleanup.
                var scheduleJson = await response.Content.ReadAsStringAsync(cts.Token);
                if (!string.IsNullOrWhiteSpace(scheduleJson))
                {
                    using var schedule = JsonDocument.Parse(scheduleJson);
                    var retentionStatus = ReportRetentionStatusExtensions.ReadRetentionStatus(schedule.RootElement);
                    if (retentionStatus.ClinicalDataUnavailableDetail() is { } unavailableDetail)
                    {
                        _logger.LogInformation("Refused to rerun report {ReportId}: retention status is {RetentionStatus}.",
                            HtmlInputSanitizer.Sanitize(request.ReportId), retentionStatus);
                        return ConflictProblem($"{unavailableDetail} The report cannot be rerun.");
                    }
                }

                var producerConfig = new ProducerConfig();

                using var producer = _adHocKafkaProducerFactory.CreateProducer(producerConfig);

                var message = new Message<string, GenerateReportValue>
                {
                    Key = facilityId,
                    Headers = CreateGenerateReportHeaders(request.MetricsMode),
                    Value = new GenerateReportValue()
                    {
                        FacilityId = facilityId,
                        ReportId = request.ReportId == null ? null : Guid.Parse(request.ReportId),
                        AdhocReportId = reportId,
                        Regenerate = true,
                        BypassSubmission = request.BypassSubmission ?? false
                    },
                };

                await producer.ProduceAsync(KafkaTopic.GenerateReportRequested.ToString(), message,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The caller went away. That is not a server error; a timeout on Report still is.
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception encountered in FacilityController.RegenerateReport");
                return Problem("An internal server error occurred.", statusCode: 500);
            }

            return Ok(new GenerateAdhocReportResponse(reportId));
        }

        private static Headers CreateGenerateReportHeaders(string? metricsMode)
        {
            var headers = new Headers();
            if (string.Equals(metricsMode, "performance", StringComparison.OrdinalIgnoreCase))
            {
                KafkaHeaderHelper.SetMetricsMode(headers, "performance");
            }

            return headers;
        }
    }
}