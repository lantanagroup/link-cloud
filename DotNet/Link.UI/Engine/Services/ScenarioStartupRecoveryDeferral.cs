namespace Automation.UI.Services;

/// <summary>
/// Scenario runs that startup recovery leaves alone because the report batch that
/// started them still has an unexpired owner lease from another process.
/// </summary>
public interface IScenarioStartupRecoveryDeferral
{
    Task<IReadOnlySet<Guid>> RunIdsToDeferAsync(CancellationToken cancellationToken);
}
