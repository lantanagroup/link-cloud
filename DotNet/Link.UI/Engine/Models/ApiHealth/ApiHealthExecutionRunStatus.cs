namespace Automation.UI.Models.ApiHealth;

public sealed class ApiHealthExecutionRunStatus
{
    public Guid RunId { get; init; }
    public Guid? SeedRunId { get; init; }
    public string? SeedRunName { get; init; }
    public string Scope { get; init; } = string.Empty;
    public string? ServiceName { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public string? Phase { get; init; }
    public string? Message { get; init; }
    public bool IsError { get; init; }
    public bool IsCompleted { get; init; }
    public bool Failed { get; init; }
    public string? Error { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    /// <summary>TestRail runs that accepted this execution's results. Empty when nothing was published.</summary>
    public List<TestRailRunReference> TestRailRuns { get; init; } = [];
    /// <summary>
    /// False when this run must not publish to TestRail.
    /// Older rows omit the field and still publish when TestRail is configured.
    /// </summary>
    public bool PublishToTestRail { get; init; } = true;

    public string RunMode => string.Equals(Scope, "All", StringComparison.OrdinalIgnoreCase) ? "All" : "Single";
}
