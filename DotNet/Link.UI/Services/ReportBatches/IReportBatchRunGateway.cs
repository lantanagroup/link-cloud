using Automation.UI.Models;
using Automation.UI.Services;
using LantanaGroup.Link.Automation.Link.Models;

namespace Link.UI.Services.ReportBatches;

/// <summary>
/// The existing run start path. A batch does not start runs any other way.
/// </summary>
public interface IReportBatchRunGateway
{
    /// <param name="initiator">
    /// The user who launched the batch. Null leaves the start to resolve whoever
    /// is on the current request, or the system when there is no request.
    /// </param>
    Task<Guid> StartAsync(
        StartScenarioRequest request,
        AutomationRunInitiator? initiator = null,
        CancellationToken cancellationToken = default);

    Task<bool> CancelRunAsync(Guid runId, CancellationToken cancellationToken = default);

    Task<AutomationRunSummary?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default);
}

public interface IReportBatchEhrLookup
{
    /// <summary>Configured name, or null when <paramref name="requestedName"/> is missing or unknown.</summary>
    string? CanonicalName(string? requestedName);
}
