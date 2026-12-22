using Automation.UI.Models;
using Automation.UI.Services;
using LantanaGroup.Link.Automation.Link.Models;

namespace Link.UI.Services.ReportBatches;

internal sealed class AutomationRunManagerBatchGateway(IAutomationRunManager runs) : IReportBatchRunGateway
{
    public async Task<Guid> StartAsync(
        StartScenarioRequest request,
        AutomationRunInitiator? initiator = null,
        CancellationToken cancellationToken = default)
    {
        if (initiator is null)
            return await runs.StartAsync(request, cancellationToken);

        // Names the run only. The start still uses the caller's own credential.
        using (LaunchedRunInitiator.Begin(initiator))
            return await runs.StartAsync(request, cancellationToken);
    }

    public Task<bool> CancelRunAsync(Guid runId, CancellationToken cancellationToken = default)
        => runs.CancelRunAsync(runId, cancellationToken);

    public Task<AutomationRunSummary?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default)
        => runs.GetRunForDisplayAsync(runId, cancellationToken);
}

internal sealed class CatalogReportBatchEhrLookup(EhrSystemCatalog catalog) : IReportBatchEhrLookup
{
    public string? CanonicalName(string? requestedName)
    {
        if (string.IsNullOrWhiteSpace(requestedName))
            return null;

        return catalog.Find(requestedName.Trim())?.Name;
    }
}
