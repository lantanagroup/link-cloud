using Census.Domain.Entities;
using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Application.Models.Exceptions;
using LantanaGroup.Link.Census.Domain.Managers;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Models;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Quartz;

namespace Census.Controllers;

[Route("api/census/config/")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class CensusConfigController : Controller
{
    /// <summary>
    /// The request's audit context. Null when the controller is constructed directly, outside a request.
    /// </summary>
    private IAuditContext? Audit => HttpContext?.RequestServices?.GetService<IAuditContext>();

    private readonly ILogger<CensusConfigController> _logger;
    private readonly ICensusConfigManager _censusConfigManager;

    public CensusConfigController(ILogger<CensusConfigController> logger, ICensusConfigManager censusConfigManager)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _censusConfigManager = censusConfigManager ?? throw new ArgumentNullException(nameof(censusConfigManager));
    }

    /// <summary>
    /// Creates a CensusConfig for o given censusConfig
    /// </summary>
    /// <param name="censusConfig"></param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>
    ///     Created: 201
    ///     Bad Request: 400
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(CensusConfigEntity))]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpPost]
    [Auditable(AuditEventType.Create, "CensusConfig")]
    //callers send a bearer token, which a browser never attaches on its own; this is the shared
    //filter the other services use to say so, and it asks for an antiforgery token from anyone else.
    [ValidateAntiForgeryOrBearerToken]
    public async Task<IActionResult> Create(CensusConfigModel censusConfig, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(censusConfig.FacilityId))
        {
            return BadRequest($"FacilityID is required.");
        }

        if (string.IsNullOrWhiteSpace(censusConfig.ScheduledTrigger))
        {
            return BadRequest("ScheduledTrigger is required.");
        }

        if (!CronExpression.IsValidExpression(censusConfig.ScheduledTrigger))
        {
            return BadRequest("ScheduledTrigger is not a valid cron expression.");
        }

        try
        {
            //this endpoint replaces a configuration the facility already has, so the event says
            //which of the two happened - as the save itself found it, not as a read beforehand did.
            var saved = await _censusConfigManager.AddOrUpdateCensusConfig(censusConfig, cancellationToken);
            RecordConfig(saved.Config, saved.Created ? AuditEventType.Create : AuditEventType.Update);

            var entity = CensusConfigModel.FromDomain(saved.Config);

            return Created(entity.FacilityId, entity);
        }
        catch (MissingTenantConfigurationException ex)
        {
            return Problem(
                detail: "No Facility for the provided FacilityId was found.",
                statusCode: StatusCodes.Status404NotFound
            );
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.Create");
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Returns the CensusConfig for a given facilityId
    /// </summary>
    /// <param name="facilityId"></param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>
    ///     Success: 200
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(CensusConfigModel))]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpGet("{facilityId}")]
    public async Task<ActionResult<CensusConfigModel>> Get(string facilityId, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _censusConfigManager.GetCensusConfigByFacilityId(facilityId, cancellationToken);
            if (response is null)
                return NotFound();

            CensusConfigModel model = new CensusConfigModel
            {
                FacilityId = response.FacilityID,
                ScheduledTrigger = response.ScheduledTrigger,
                Enabled = response.Enabled
            };
            return Ok(model);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.Get");
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Updates a CensusConfig for a given censusConfigModel and facilityId
    /// </summary>
    /// <param name="censusConfig"></param>
    /// <param name="facilityId"></param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>
    ///     Created: 201
    ///     Accepted: 202
    ///     Bad Scheduled Trigger: 400
    ///     Missing Facility ID: 400
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status202Accepted, Type = typeof(CensusConfigEntity))]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(CensusConfigEntity))]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpPut("{facilityId}")]
    [Auditable(AuditEventType.Update, "CensusConfig")]
    public async Task<ActionResult<CensusConfigModel>> Put(CensusConfigModel censusConfig, string facilityId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(censusConfig.FacilityId))
        {
            return BadRequest($"FacilityID is required.");
        }

        if (string.IsNullOrWhiteSpace(censusConfig.ScheduledTrigger))
        {
            return BadRequest("ScheduledTrigger is required.");
        }

        if (!string.Equals(facilityId, censusConfig.FacilityId, StringComparison.OrdinalIgnoreCase))
        {
            return BadRequest($"FacilityID in request path does not match facility in request body.");
        }

        if (!CronExpression.IsValidExpression(censusConfig.ScheduledTrigger))
        {
            return BadRequest("ScheduledTrigger is not a valid cron expression.");
        }

        try
        {
            var saved = await _censusConfigManager.AddOrUpdateCensusConfig(censusConfig, cancellationToken);
            var entity = saved.Config;

            //a PUT for a facility with no configuration creates one, so the event says which happened.
            //The status code is read from the same answer, so the two cannot disagree.
            RecordConfig(entity, saved.Created ? AuditEventType.Create : AuditEventType.Update);

            if (!saved.Created)
            {
                return Accepted(CensusConfigModel.FromDomain(entity));
            }
            else
            {
                return Created(entity.Id.ToString(), CensusConfigModel.FromDomain(entity));
            }
        }
        catch (MissingTenantConfigurationException ex)
        {
            return BadRequest(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.Put");
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Disables census scheduling for a facility and removes its cron jobs.
    /// </summary>
    /// <param name="facilityId"></param>
    /// <param name="cancellationToken"></param>
    /// <returns>
    ///     No Content: 204
    ///     Bad Request: 400
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpDelete("{facilityId}/jobs")]
    [Auditable(AuditEventType.Delete, "CensusConfig", "Job Deleted")]
    public async Task<IActionResult> DisableFacilityJobs(string facilityId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return BadRequest("FacilityID is required.");

        try
        {
            RecordConfig(await _censusConfigManager.DisableFacility(facilityId, cancellationToken));
            return NoContent();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.DisableFacilityJobs");
            return Problem(
                detail: "An error occurred while disabling census jobs.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Enables census scheduling for a facility and recreates its cron jobs.
    /// </summary>
    /// <param name="facilityId"></param>
    /// <param name="cancellationToken"></param>
    /// <returns>
    ///     No Content: 204
    ///     Bad Request: 400
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpPatch("{facilityId}/jobs/restore")]
    [Auditable(AuditEventType.Restore, "CensusConfig", "Job Restore")]
    public async Task<IActionResult> EnableFacilityJobs(string facilityId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return BadRequest("FacilityID is required.");

        try
        {
            RecordConfig(await _censusConfigManager.EnableFacility(facilityId, cancellationToken));
            return NoContent();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.EnableFacilityJobs");
            return Problem(
                detail: "An error occurred while restoring census jobs.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Deletes the CensusConfig for a given facilityId
    /// </summary>
    /// <param name="facilityId"></param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>
    ///     No Content: 204
    ///     Server Error: 500
    /// </returns>
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    [HttpDelete("{facilityId}")]
    [Auditable(AuditEventType.Delete, "CensusConfig")]
    public async Task<IActionResult> Delete(string facilityId, CancellationToken cancellationToken = default)
    {
        try
        {
            RecordConfig(await _censusConfigManager.DeleteCensusConfigByFacilityId(facilityId, cancellationToken));

            return Accepted();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception encountered in CensusConfigController.Delete");
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Tells the audit event which configuration the request acted on.
    /// </summary>
    /// <remarks>
    /// These routes carry the facility and never the configuration's own id, so nothing but the
    /// handler can name the row. The facility is taken from the row as well: it is the stored value
    /// rather than the caller's spelling of it, and the POST has it only in its body. A facility with
    /// no configuration leaves the event without a record id, because there was no row to act on.
    /// </remarks>
    /// <param name="config">The configuration the manager acted on, or null when there was none.</param>
    /// <param name="action">What happened, on the endpoints that create on one branch and update on another.</param>
    private void RecordConfig(CensusConfigEntity? config, AuditEventType? action = null)
    {
        if (Audit is not { } audit)
        {
            return;
        }

        if (action is not null)
        {
            audit.ActionOverride = action;
        }

        if (config is null)
        {
            return;
        }

        audit.RecordId = config.Id;
        audit.FacilityId = config.FacilityID;
    }
}