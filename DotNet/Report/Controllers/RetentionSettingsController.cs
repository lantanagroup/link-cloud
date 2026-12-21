using LantanaGroup.Link.Report.Application.Options;
using LantanaGroup.Link.Report.Models;
using Link.Authorization.Policies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LantanaGroup.Link.Report.Controllers;

/// <summary>
/// Reads the retention settings a person needs before requesting a run.
/// </summary>
[Route("api/report/retention-settings")]
[Authorize(Policy = PolicyNames.IsLinkAdmin)]
[ApiController]
public class RetentionSettingsController : ControllerBase
{
    private readonly RetentionCheckSettings _settings;

    /// <summary>
    /// Creates the controller.
    /// </summary>
    public RetentionSettingsController(RetentionCheckSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <summary>
    /// Returns the configured retention window and the limits on a requested one.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK, Type = typeof(RetentionSettingsModel))]
    public ActionResult<RetentionSettingsModel> Get()
    {
        var window = _settings.Window is null ? null : RetentionWindowParser.Format(_settings.Window);

        return Ok(new RetentionSettingsModel(window, RetentionWindowParser.MaxMonths, RetentionWindowParser.MaxDays));
    }
}
