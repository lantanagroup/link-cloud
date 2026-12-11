namespace Automation.UI.Services.ApiHealth;

public interface IApiHealthExecutionRunManager
{
    /// <param name="publishToTestRail">
    /// When false, this run does not publish to TestRail. True follows Automation:TestRail:Enabled.
    /// </param>
    Task<Guid> StartAllAsync(bool publishToTestRail = true);

    bool TryGetRun(Guid runId, out ApiHealthRunInfo runInfo);

    IReadOnlyList<ApiHealthStoredEvent> GetEventsSince(Guid runId, long afterSequence);
}
