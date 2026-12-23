using LantanaGroup.Link.DataAcquisition.Domain.Application.Managers;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Models.Exceptions;
using LantanaGroup.Link.DataAcquisition.Domain.Application.Queries;
using LantanaGroup.Link.DataAcquisition.Models;
using LantanaGroup.Link.Shared.Application.Enums;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Net;

namespace LantanaGroup.Link.DataAcquisition.Controllers;

[Route("api/data-acquisition/encounter-mappings")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class EncounterMappingController : Controller
{
    private const int MaxPageSize = 100;

    // Sort is supported on the scalar EncounterMapping columns; LocationId is not sortable because it
    // is a derived, multi-valued projection (resolved via join after paging), not a column on the row.
    private static readonly HashSet<string> AllowedSortBy = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(EncounterMappingModel.EncounterMappingId),
        nameof(EncounterMappingModel.EncounterId),
        nameof(EncounterMappingModel.PatientId),
        nameof(EncounterMappingModel.MappedToOrg),
        nameof(EncounterMappingModel.CreateDate),
        nameof(EncounterMappingModel.ModifiedDate)
    };

    private readonly ILogger<EncounterMappingController> _logger;
    private readonly IEncounterMappingManager _manager;
    private readonly IEncounterMappingQueries _queries;

    public EncounterMappingController(
        ILogger<EncounterMappingController> logger,
        IEncounterMappingManager manager,
        IEncounterMappingQueries queries)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _queries = queries ?? throw new ArgumentNullException(nameof(queries));
    }

    // Run before ApiController's automatic 400 so binding errors don't expose CLR types.
    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (ModelState.IsValid || (!HttpMethods.IsPost(Request.Method) && !HttpMethods.IsPut(Request.Method)))
            return;

        foreach (var field in new[] { "Facility", "Patient", "Encounter" })
        {
            if (ModelState.GetFieldValidationState(field + "Id") == Microsoft.AspNetCore.Mvc.ModelBinding.ModelValidationState.Invalid)
            {
                context.Result = Problem(statusCode: 400, title: "One or more validation errors occurred.",
                    detail: $"{field} ID is required.");
                return;
            }
        }

        var invalidFlag = ModelState.Keys.Any(key =>
            key.Equals("MappedToOrg", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("$.mappedToOrg", StringComparison.OrdinalIgnoreCase));
        context.Result = Problem(statusCode: 400, title: "Bad Request",
            detail: invalidFlag ? "Invalid value for 'mappedToOrg'. Expected a boolean." : "Invalid request body.");
    }

    /// <summary>
    /// GET /api/data-acquisition/encounter-mappings/{id}
    /// </summary>
    [HttpGet("{id:int}")]
    [ActionName(nameof(GetByIdAsync))]
    [ProducesResponseType(typeof(EncounterMappingModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _queries.GetByIdAsync(id, cancellationToken);

            if (result == null)
                return Problem(title: "Not Found",
                               detail: $"EncounterMapping with id {id} not found.",
                               statusCode: (int)HttpStatusCode.NotFound);

            return Ok(result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while retrieving EncounterMapping with id {id}", id);
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// GET /api/data-acquisition/encounter-mappings/facilities/{facilityId}
    /// Returns 200 OK with empty list [] when none exist.
    /// </summary>
    [HttpGet("facilities/{facilityId}")]
    [ProducesResponseType(typeof(List<EncounterMappingModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> GetByFacilityIdAsync(string facilityId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            facilityId = facilityId.SanitizeAndRemove();

            var result = await _queries.GetByFacilityIdAsync(facilityId, cancellationToken);
            return Ok(result);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while retrieving EncounterMappings for facilityId {facilityId}", facilityId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// GET /api/data-acquisition/encounter-mappings/facilities/{facilityId}/encounters/{encounterId}
    /// </summary>
    [HttpGet("facilities/{facilityId}/encounters/{encounterId}")]
    [ProducesResponseType(typeof(EncounterMappingModel), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> GetByFacilityIdAndEncounterIdAsync(string facilityId, string encounterId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            if (string.IsNullOrWhiteSpace(encounterId))
                throw new BadRequestException("encounterId is required.");

            facilityId = facilityId.SanitizeAndRemove();
            encounterId = encounterId.SanitizeAndRemove();

            var result = await _queries.GetByFacilityIdAndEncounterIdAsync(facilityId, encounterId, cancellationToken);

            if (result == null)
                return Problem(title: "Not Found",
                               detail: $"EncounterMapping for facilityId {facilityId.Sanitize()} and encounterId {encounterId.Sanitize()} not found.",
                               statusCode: (int)HttpStatusCode.NotFound);

            return Ok(result);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while retrieving EncounterMapping for facilityId {facilityId} and encounterId {encounterId}",
                facilityId.Sanitize(), encounterId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// GET /api/data-acquisition/encounter-mappings/facilities/{facilityId}/patients/{patientId}
    /// Returns 200 OK with empty list [] when none exist.
    /// </summary>
    [HttpGet("facilities/{facilityId}/patients/{patientId}")]
    [ProducesResponseType(typeof(List<EncounterMappingModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> GetByFacilityIdAndPatientIdAsync(string facilityId, string patientId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            if (string.IsNullOrWhiteSpace(patientId))
                throw new BadRequestException("patientId is required.");

            facilityId = facilityId.SanitizeAndRemove();
            patientId = patientId.SanitizeAndRemove();

            var result = await _queries.GetByFacilityIdAndPatientIdAsync(facilityId, patientId, cancellationToken);
            return Ok(result);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while retrieving EncounterMappings for facilityId {facilityId} and patientId {patientId}",
                facilityId.Sanitize(), patientId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// GET /api/data-acquisition/encounter-mappings/facilities/{facilityId}/search
    /// </summary>
    /// <remarks>Page size defaults to 10 and must be positive. Values above 100 are capped at 100. Supplied IDs must be nonblank and unchanged by sanitization.</remarks>
    [HttpGet("facilities/{facilityId}/search")]
    [ProducesResponseType(typeof(PagedConfigModel<EncounterMappingModel>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> SearchAsync(
        string facilityId,
        [FromQuery] EncounterMappingSearchParameters searchParams,
        int pageNumber = 1,
        int pageSize = 10,
        string? sortBy = null,
        SortOrder? sortOrder = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            if (pageNumber < 1)
                return Problem(statusCode: 400, title: "One or more validation errors occurred.",
                    detail: "Invalid Page Number. Page Number must be greater than or equal to 1.");

            if (pageSize < 1)
                return Problem(statusCode: 400, title: "Bad Request", detail: "pageSize must be greater than zero.");

            pageSize = Math.Min(pageSize, MaxPageSize);
            if ((long)(pageNumber - 1) * pageSize > int.MaxValue)
                return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid page offset.");

            var sanitizedFacilityId = facilityId.SanitizeAndRemove();
            if (sanitizedFacilityId != facilityId)
                return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid facilityId.");

            sortBy = sortBy?.SanitizeAndRemove();
            if (!string.IsNullOrWhiteSpace(sortBy) && !AllowedSortBy.Contains(sortBy))
                throw new BadRequestException($"Invalid sortBy. Allowed values: {string.Join(", ", AllowedSortBy)}");

            searchParams ??= new EncounterMappingSearchParameters();

            var search = new EncounterMappingSearchModel
            {
                FacilityId = sanitizedFacilityId,
                PatientId = searchParams.PatientId?.SanitizeAndRemove(),
                EncounterId = searchParams.EncounterId?.SanitizeAndRemove(),
                MappedToOrg = searchParams.MappedToOrg
            };

            if (searchParams.PatientId is not null &&
                (string.IsNullOrWhiteSpace(search.PatientId) || search.PatientId != searchParams.PatientId))
                return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid patientId.");

            if (searchParams.EncounterId is not null &&
                (string.IsNullOrWhiteSpace(search.EncounterId) || search.EncounterId != searchParams.EncounterId))
                return Problem(statusCode: 400, title: "Bad Request", detail: "Invalid encounterId.");

            var result = await _queries.SearchAsync(search, pageNumber, pageSize, sortBy, sortOrder, cancellationToken);

            // Always 200, even when empty, so the UI can render its empty state with valid paging metadata.
            return Ok(result);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while searching EncounterMappings for facilityId {facilityId}", facilityId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// PUT /api/data-acquisition/encounter-mappings/{id}
    /// Updates the MappedToOrg flag for the specified EncounterMapping.
    /// </summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(typeof(EncounterMappingModel), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> UpdateByIdAsync(int id, [FromBody] UpdateEncounterMappingApiModel model, CancellationToken cancellationToken = default)
    {
        try
        {
            if (model == null)
                throw new BadRequestException("Request body is required.");

            var updateModel = new UpdateEncounterMappingModel { MappedToOrg = model.MappedToOrg };
            var updated = await _manager.UpdateByIdAsync(id, updateModel, cancellationToken);
            return Accepted(updated);
        }
        catch (KeyNotFoundException ex)
        {
            _logger.LogError(ex, "KeyNotFoundException occurred.");
            return Problem(title: "Not Found", detail: ex.Message, statusCode: (int)HttpStatusCode.NotFound);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while updating EncounterMapping id {id}", id);
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// PUT /api/data-acquisition/encounter-mappings/facilities/{facilityId}/encounters/{encounterId}
    /// Updates the MappedToOrg flag for the specified encounter within a facility.
    /// </summary>
    [HttpPut("facilities/{facilityId}/encounters/{encounterId}")]
    [ProducesResponseType(typeof(EncounterMappingModel), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> UpdateByFacilityIdAndEncounterIdAsync(string facilityId, string encounterId, [FromBody] UpdateEncounterMappingApiModel model, CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            if (string.IsNullOrWhiteSpace(encounterId))
                throw new BadRequestException("encounterId is required.");

            if (model == null)
                throw new BadRequestException("Request body is required.");

            facilityId = facilityId.SanitizeAndRemove();
            encounterId = encounterId.SanitizeAndRemove();

            var updateModel = new UpdateEncounterMappingModel { MappedToOrg = model.MappedToOrg };
            var updated = await _manager.UpdateByFacilityIdAndEncounterIdAsync(facilityId, encounterId, updateModel, cancellationToken);
            return Accepted(updated);
        }
        catch (KeyNotFoundException ex)
        {
            _logger.LogError(ex, "KeyNotFoundException occurred.");
            return Problem(title: "Not Found", detail: ex.Message, statusCode: (int)HttpStatusCode.NotFound);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while updating EncounterMapping for facilityId {facilityId} and encounterId {encounterId}",
                facilityId.Sanitize(), encounterId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// DELETE /api/data-acquisition/encounter-mappings/facilities/{facilityId}
    /// Removes every encounter mapping for this facility. A facility with none is a no-op.
    /// </summary>
    [HttpDelete("facilities/{facilityId}")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> DeleteByFacilityIdAsync(string facilityId, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            facilityId = facilityId.SanitizeAndRemove();
            if (string.IsNullOrWhiteSpace(facilityId))
                throw new BadRequestException("facilityId is required.");

            await _manager.DeleteByFacilityIdAsync(facilityId, cancellationToken);
            return Accepted();
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while deleting EncounterMappings for facilityId {facilityId}", facilityId.Sanitize());
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }

    /// <summary>
    /// POST /api/data-acquisition/encounter-mappings
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryOrBearerToken]
    [ProducesResponseType(typeof(EncounterMappingModel), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult> CreateAsync([FromBody] CreateEncounterMappingModel model, CancellationToken cancellationToken = default)
    {
        try
        {
            if (model == null)
            {
                throw new BadRequestException("Request body is required.");
            }

            model.FacilityId = model.FacilityId.SanitizeAndRemove();
            model.PatientId = model.PatientId.SanitizeAndRemove();
            model.EncounterId = model.EncounterId.SanitizeAndRemove();

            // re-evaluate after sanitization
            ModelState.Clear(); 
            if (!TryValidateModel(model))
            {
                return ValidationProblem(ModelState);
            }

            var created = await _manager.CreateAsync(model, cancellationToken);
            return CreatedAtAction(nameof(GetByIdAsync), new { id = created.EncounterMappingId }, created);
        }
        catch (EntityAlreadyExistsException ex)
        {
            _logger.LogError(ex, "EntityAlreadyExistsException occurred.");
            return Problem(title: "Conflict",
                detail: "The request could not be completed because it conflicts with the current state of the resource.",
                statusCode: (int)HttpStatusCode.Conflict);
        }
        catch (NotFoundException ex)
        {
            _logger.LogError(ex, "NotFoundException occurred.");
            return Problem(title: "Not Found", detail: ex.Message, statusCode: (int)HttpStatusCode.NotFound);
        }
        catch (BadRequestException ex)
        {
            _logger.LogError(ex, "BadRequestException occurred.");
            return Problem(title: "Bad Request", detail: ex.Message, statusCode: (int)HttpStatusCode.BadRequest);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "An exception occurred while creating an EncounterMapping.");
            return Problem(title: "Internal Server Error", detail: ex.Message, statusCode: (int)HttpStatusCode.InternalServerError);
        }
    }
}
