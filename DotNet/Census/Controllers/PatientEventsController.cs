using LantanaGroup.Link.Census.Application.Models;
using LantanaGroup.Link.Census.Domain.Managers;
using LantanaGroup.Link.Census.Domain.Queries;
using LantanaGroup.Link.Shared.Application.Auditing;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Models;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LantanaGroup.Link.Census.Controllers;

[Route("api/census/patient-events/")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class PatientEventsController : Controller
{
    /// <summary>
    /// The request's audit context. Null when the controller is constructed directly, outside a request.
    /// </summary>
    private IAuditContext? Audit => HttpContext?.RequestServices?.GetService<IAuditContext>();

    private readonly ILogger<PatientEventsController> _logger;
    private readonly IPatientEventManager _patientEventManager;
    private readonly IPatientEventQueries _patientEventQueries;
    private readonly IPatientEncounterQueries _patientEncounterQueries;

    public PatientEventsController(
        ILogger<PatientEventsController> logger,
        IPatientEventManager patientEventManager,
        IPatientEventQueries patientEventQueries,
        IPatientEncounterQueries patientEncounterQueries
    )
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _patientEventManager = patientEventManager ?? throw new ArgumentNullException(nameof(patientEventManager));
        _patientEventQueries = patientEventQueries ?? throw new ArgumentNullException(nameof(patientEventQueries));
        _patientEncounterQueries = patientEncounterQueries ?? throw new ArgumentNullException(nameof(patientEncounterQueries));
    }

    /// <summary>
    /// Returns all events stored in the dbo.PatientEvents data store for the given facility.
    /// </summary>
    /// <remarks>
    /// GET: api/patient-events?facilityId={facilityId}&correlationId={correlationId}&startDate={startDate}&endDate={endDate}
    /// </remarks>
    /// <param name="facilityId">The unique identifier for the facility. (Required)</param>
    /// <param name="correlationId">Optional correlation ID to filter events.</param>
    /// <param name="startDate">Optional start date to filter events.</param>
    /// <param name="endDate">Optional end date to filter events.</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>A list of patient events for the specified facility.</returns>
    [HttpGet]
    public async Task<ActionResult<PagedConfigModel<PatientEventModel>>> GetPatientEvents(
        string facilityId,
        string? correlationId,
        DateTime? startDate,
        DateTime? endDate,
        string? sortBy,
        SortOrder? sortOrder,
        int pageSize = 10,
        int pageNumber = 1,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(facilityId))
            return BadRequest("facilityId is required.");

        try
        {
            var events = await _patientEventQueries.GetPagedPatientEvents(
                facilityId,
                correlationId,
                startDate,
                endDate,
                sortBy,
                sortOrder,
                pageSize,
                pageNumber,
                cancellationToken
            );

            if (events is null || events.Records == null || !events.Records.Any())
            {
                return NotFound($"No patient events found for facility {facilityId}.");
            }

            return Ok(events);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving patient events for facility {FacilityId}", facilityId.Replace(Environment.NewLine, "").Replace("\n", "").Replace("\r", ""));
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Replays the events recorded for a correlation id up to a point in time and returns the encounter they described then.
    /// </summary>
    /// <remarks>
    /// GET: api/census/patient-events/encounter-snapshots?correlationId={correlationId}&amp;facilityId={facilityId}&amp;dateThreshold={dateThreshold}
    ///
    /// The threshold is compared with when Census recorded each event (its CreateDate), not the event's own clinical date, so
    /// the result is what Census believed at that moment - an ADT message that arrived late is left out of a snapshot taken
    /// before it arrived. The stored materialized view is neither read nor changed. Unlike
    /// <c>patient-encounters/historical</c>, which filters the current encounters by admit and discharge dates, this rebuilds
    /// the encounter from the events alone. The returned Id and CreateDate are generated by the replay, not stored values.
    /// </remarks>
    /// <param name="correlationId">The correlation id of the visit to replay. (Required)</param>
    /// <param name="facilityId">The facility the visit belongs to. (Required)</param>
    /// <param name="dateThreshold">Include events recorded at or before this moment; treated as UTC unless it carries an offset. Defaults to now.</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>The encounter as of the threshold, or 404 when no event recorded by then admits the patient.</returns>
    [HttpGet("encounter-snapshots")]
    [ProducesResponseType(typeof(PatientEncounterModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PatientEncounterModel>> GetPatientEncounterSnapshot(
        string correlationId,
        string facilityId,
        DateTime? dateThreshold = null,
        CancellationToken cancellationToken = default)
    {
        correlationId = HtmlInputSanitizer.SanitizeAndRemove(correlationId ?? string.Empty);
        facilityId = HtmlInputSanitizer.SanitizeAndRemove(facilityId ?? string.Empty);

        if (string.IsNullOrWhiteSpace(correlationId))
            return BadRequest("correlationId is required.");
        if (string.IsNullOrWhiteSpace(facilityId))
            return BadRequest("facilityId is required.");

        // CreateDate is stored in UTC; model binding turns a value with an offset into local time.
        var threshold = dateThreshold switch
        {
            null => DateTime.UtcNow,
            { Kind: DateTimeKind.Local } local => local.ToUniversalTime(),
            { } other => DateTime.SpecifyKind(other, DateTimeKind.Utc)
        };

        try
        {
            var snapshot = await _patientEncounterQueries.GetSnapshotAsOf(facilityId, correlationId, threshold, cancellationToken);

            if (snapshot is null)
                return NotFound($"No encounter for correlation ID {correlationId} as of {threshold:O}.");

            return Ok(snapshot);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error building patient encounter snapshot for correlation ID {CorrelationId}", correlationId);
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Deletes a patient event and rebuilds the materialized view for the related correlation id.
    /// </summary>
    /// <remarks>
    /// DELETE: api/patient-events/{id}
    /// </remarks>
    /// <param name="id">The unique identifier of the patient event to delete. (Required)</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>Accepted if deletion is successful; error details otherwise.</returns>
    [HttpDelete("{id}")]
    [Auditable(AuditEventType.Delete, "PatientEvents")]
    public async Task<IActionResult> DeletePatientEvent(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return BadRequest("Patient event ID is required.");
        }

        try
        {
            var deleted = await _patientEventQueries.ExecuteInTransactionAsync(async token =>
            {
                var patientEvent = await _patientEventQueries.GetPatientEventById(id, token);
                var patientEventFaciltyId = patientEvent?.FacilityId;

                if (string.IsNullOrWhiteSpace(patientEventFaciltyId))
                {
                    return false;
                }

                //the route names the event and nothing else; whose it was is only on the row, which
                //is gone once it is deleted.
                if (Audit is { } audit)
                {
                    audit.FacilityId = patientEventFaciltyId;
                    audit.PatientId = patientEvent!.SourcePatientId;
                }

                await _patientEventManager.DeletePatientEventById(id, token);
                await _patientEncounterQueries.RebuildPatientEncounterTable(
                    facilityId: patientEventFaciltyId,
                    correlationId: null,
                    useTransaction: false,
                    cancellationToken: token
                );

                return true;
            }, cancellationToken);

            return deleted ? Accepted() : NotFound($"Patient event with ID {id} not found.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting patient event with ID {Id}", id.SanitizeForLog());
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }
    }

    /// <summary>
    /// Deletes the patient event store for the given correlation id and removes the corresponding materialized view.
    /// </summary>
    /// <remarks>
    /// DELETE: api/patient-events/visit/{correlationId}
    /// </remarks>
    /// <param name="correlationId">The correlation ID for the visit to delete. (Required)</param>
    /// <param name="cancellationToken">Cancellation token for the request.</param>
    /// <returns>Accepted if deletion is successful; error details otherwise.</returns>
    [HttpDelete("visit/{correlationId}")]
    [Auditable(AuditEventType.Delete, "PatientEvents", "Visit deleted")]
    public async Task<IActionResult> DeletePatientEventsByCorrelation(string correlationId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            return BadRequest("Correlation ID is required.");
        }

        try
        {
            await _patientEventQueries.ExecuteInTransactionAsync(async token =>
            {
                var deleted = await _patientEventQueries.DeletePatientEventByCorrelationId(correlationId, token);

                //a visit is many rows, so the event names none of them - but it does name whose
                //visit it was. A patient merge can leave a visit's events under more than one patient
                //id, and the event has room for one: the id on the most recent event, since a merge
                //records its event under the surviving patient. Both are set on every attempt, to
                //nothing when nothing was deleted, so a retry never keeps what an attempt that
                //rolled back found.
                if (Audit is { } audit)
                {
                    var latest = deleted?.OrderByDescending(e => e.EventDate).ThenByDescending(e => e.CreateDate).FirstOrDefault();
                    audit.FacilityId = latest?.FacilityId;
                    audit.PatientId = latest?.SourcePatientId;
                }

                await _patientEncounterQueries.RebuildPatientEncounterTable(
                    facilityId: null,
                    correlationId: correlationId,
                    useTransaction: false,
                    cancellationToken: token
                );
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting patient events for correlation ID {CorrelationId}", correlationId.SanitizeForLog());
            return Problem(
                detail: "An error occurred while processing your request.",
                statusCode: StatusCodes.Status500InternalServerError
            );
        }

        return Accepted();
    }
}
