using System.Security.Claims;
using LantanaGroup.Link.Report.Application.Interfaces;
using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Domain.Enums;
using LantanaGroup.Link.Report.Domain.Managers;
using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Report.Models;
using LantanaGroup.Link.Shared.Application.Filters;
using LantanaGroup.Link.Shared.Application.Models.Responses;
using LantanaGroup.Link.Shared.Application.Models.Retention;
using LantanaGroup.Link.Shared.Application.Services.Security;
using Link.Authorization.Infrastructure;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace LantanaGroup.Link.Report.Controllers;

/// <summary>
/// Starts retention runs and reads the cleanup history. See dev-docs/retention-check.md.
/// </summary>
[Route("api/report/retention-runs")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class RetentionRunController : ControllerBase
{
    /// <summary>
    /// The initiator recorded when the caller's token names no user, such as with anonymous access turned on.
    /// </summary>
    public const string UnknownUser = "Unknown";

    private const int DefaultPageSize = 10;
    private const int MaxPageSize = 100;

    // The lengths of the RetentionCleanup columns.
    private const int MaxUserIdLength = 100;
    private const int MaxUserNameLength = 256;

    private readonly IManualRetentionRun _manualRun;
    private readonly IRetentionRunQuery _runQuery;

    /// <summary>
    /// Creates the controller.
    /// </summary>
    public RetentionRunController(IManualRetentionRun manualRun, IRetentionRunQuery runQuery)
    {
        _manualRun = manualRun ?? throw new ArgumentNullException(nameof(manualRun));
        _runQuery = runQuery ?? throw new ArgumentNullException(nameof(runQuery));
    }

    /// <summary>
    /// Starts a retention run, which permanently deletes the clinical data of every report past the window.
    /// </summary>
    /// <param name="request">The window to use. Leave it out to use the configured one.</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    /// <response code="200">No report was eligible, so nothing was started.</response>
    /// <response code="201">The run started. The Location header points at it.</response>
    /// <response code="400">The window is not valid.</response>
    /// <response code="409">
    /// Another run is still in progress. <c>activeRunId</c> and <c>activeRunStartedDateTime</c> name it, when it
    /// has recorded a cleanup.
    /// </response>
    /// <response code="500">The retention configuration is invalid, or the run could not be started.</response>
    [HttpPost]
    [ValidateAntiForgeryOrBearerToken]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(RetentionRunStartedModel))]
    [ProducesResponseType(StatusCodes.Status201Created, Type = typeof(RetentionRunStartedModel))]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status409Conflict, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status500InternalServerError, Type = typeof(ProblemDetails))]
    public async Task<IActionResult> Create(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RetentionRunRequestModel? request,
        CancellationToken cancellationToken)
    {
        RetentionWindow? window = null;
        if (request?.Window is not null &&
            !RetentionWindowParser.TryParse(request.Window.Sanitize(), out window, out var error))
        {
            return Problem($"The window {error}", statusCode: StatusCodes.Status400BadRequest, title: "Bad Request");
        }

        var result = await _manualRun.RequestAsync(window, UserId(), UserName(), cancellationToken);

        switch (result.Status)
        {
            case ManualRetentionRunStatus.Started:
                return Created($"/api/report/retention-runs/{result.Run!.RunId}", ToModel(result.Run, result.Outcome!));
            case ManualRetentionRunStatus.NothingEligible:
                return Ok(ToModel(result.Run!, result.Outcome!) with { RunId = null });
            case ManualRetentionRunStatus.Refused:
                return Refusal(result.ActiveRun);
            default:
                return Problem($"No retention run was started. {result.FailureReason}",
                               statusCode: StatusCodes.Status500InternalServerError,
                               title: "Internal Server Error");
        }
    }

    /// <summary>
    /// Returns a page of retention runs, newest first.
    /// </summary>
    /// <param name="pageSize">Runs per page, from 1 to 100 (default: 10).</param>
    /// <param name="pageNumber">Page number (default: 1).</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(PagedConfigModel<RetentionRunModel>))]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<PagedConfigModel<RetentionRunModel>>> Search(
        int pageSize = DefaultPageSize,
        int pageNumber = 1,
        CancellationToken cancellationToken = default)
    {
        if (pageSize < 1 || pageSize > MaxPageSize)
        {
            pageSize = DefaultPageSize;
        }

        if (pageNumber < 1)
        {
            pageNumber = 1;
        }

        return Ok(await _runQuery.SearchAsync(pageSize, pageNumber, cancellationToken));
    }

    /// <summary>
    /// Returns one retention run with its cleanups and what each service answered.
    /// </summary>
    /// <param name="runId">The run's id.</param>
    /// <param name="cancellationToken">The request cancellation token.</param>
    [HttpGet("{runId}")]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(RetentionRunDetailModel))]
    [ProducesResponseType(StatusCodes.Status400BadRequest, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status404NotFound, Type = typeof(ProblemDetails))]
    [ProducesResponseType(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<RetentionRunDetailModel>> GetById(string runId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(runId, out var id))
        {
            return Problem("Invalid Id format", statusCode: StatusCodes.Status400BadRequest, title: "Bad Request");
        }

        var run = await _runQuery.FindAsync(id, cancellationToken);
        if (run is null)
        {
            return Problem($"There is no retention run {id}.",
                           statusCode: StatusCodes.Status404NotFound,
                           title: "Not Found");
        }

        return Ok(run);
    }

    private ObjectResult Refusal(ActiveRetentionRun? activeRun)
    {
        var detail = activeRun is null
            ? "Another retention run is being started. Try again when it is finished."
            : $"Retention run {activeRun.RunId}, started {activeRun.StartedDateTime:u}, is still in progress. " +
              "Try again when every service has replied to it.";
        var result = Problem(detail, statusCode: StatusCodes.Status409Conflict, title: "Conflict");

        if (activeRun is not null && result.Value is ProblemDetails problem)
        {
            problem.Extensions["activeRunId"] = activeRun.RunId;
            problem.Extensions["activeRunStartedDateTime"] = activeRun.StartedDateTime;
        }

        return result;
    }

    private string UserId()
    {
        return Truncate(Claim(LinkAuthorizationConstants.LinkSystemClaims.Subject) ?? UnknownUser, MaxUserIdLength);
    }

    // Not every identity provider sends a name, so the email stands in for it.
    private string UserName()
    {
        var fullName = string.Join(' ', new[] { Claim("given_name"), Claim("family_name") }.OfType<string>());
        var name = Claim("name") ??
                   (fullName.Length > 0 ? fullName : null) ??
                   Claim(LinkAuthorizationConstants.LinkSystemClaims.Email) ??
                   UnknownUser;

        return Truncate(name, MaxUserNameLength);
    }

    private string? Claim(string type)
    {
        var value = User.FindFirstValue(type);

        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Truncate(string text, int maxLength)
    {
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    private static RetentionRunStartedModel ToModel(RetentionRunRequest run, RetentionRunOutcome outcome)
    {
        return new RetentionRunStartedModel
        {
            RunId = run.RunId,
            Window = RetentionWindowParser.Format(run.Window),
            CutoffDateTime = run.CutoffDateTime,
            CleanupCount = outcome.CleanupCount,
            ReportCount = outcome.ReportCount,
            SkippedReportCount = outcome.SkippedReportCount
        };
    }
}
