using System.Globalization;
using LantanaGroup.Link.Shared.Application.Models.Responses;

namespace Automation.UI.Models.Metrics;

public class MetricsRunListItem
{
    public Guid RunId { get; set; }
    public Guid? ScenarioId { get; set; }
    public string ScenarioName { get; set; } = "";
    public string Outcome { get; set; } = "";
    public double E2eDurationSeconds { get; set; }
    public bool BenchmarkPass { get; set; } = true;
    public bool StagesUnavailable { get; set; }
    public bool StagesIncomplete { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public int ScenarioVersion { get; set; } = 1;
    public string? SetupSummary { get; set; }
    public double? PatientsPerMinute { get; set; }
    public int PatientCount { get; set; }

    public string PatientCountText =>
        PatientCount > 0 ? PatientCount.ToString(CultureInfo.InvariantCulture) : "—";
}

public sealed class MetricsRunDetailViewModel : MetricsRunListItem
{
    /// <summary>
    /// False when the operational run (logs, diagnostics) was deleted.
    /// The metrics snapshot can still be viewed.
    /// </summary>
    public bool RunAvailable { get; set; }

    public string? BenchmarkKey { get; set; }
    public double? ResourcesPerSecond { get; set; }
    public string? ThetisGitSha { get; set; }
    public int Seed { get; set; }
    public long GenerationDurationMs { get; set; }
    public string? ScenarioFingerprint { get; set; }
    public Dictionary<string, StageSnapshot> Stages { get; set; } = new(StringComparer.Ordinal);
    public IReadOnlyList<ProcessUtilizationItemView> ProcessUtilization { get; set; } = [];
    public IReadOnlyList<ApiLatencyItemView> ApiLatency { get; set; } = [];
    public IReadOnlyList<ApiRouteLatencyItemView> SlowestApiRoutes { get; set; } = [];
    public IReadOnlyList<string> BenchmarkViolations { get; set; } = [];
    public IReadOnlyList<string> RegressionFlags { get; set; } = [];
    public Guid? PreviousRunId { get; set; }
    public ResourceCacheView ResourceCache { get; set; } = new();

    /// <summary>Where "View previous run" goes. The run page and the metrics page set this.</summary>
    public string? PreviousRunHref { get; set; }

    public IReadOnlyList<ValidatorOutcomeSnapshotView> Validators { get; set; } = [];
}

public sealed class StageSnapshot
{
    public bool Unavailable { get; set; }
    public long Count { get; set; }
    public double? P50Ms { get; set; }
    public double? P95Ms { get; set; }
    public double? P99Ms { get; set; }
    public long ErrorCount { get; set; }
}

public sealed class ProcessUtilizationItemView
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hint { get; set; } = "";
    public bool Unavailable { get; set; }
    public double? AvgCpuCores { get; set; }
    public double? PeakCpuCores { get; set; }
    public double? AvgCpuPercent { get; set; }
    public double? PeakCpuPercent { get; set; }
    public double? AvgMemoryBytes { get; set; }
    public double? PeakMemoryBytes { get; set; }
}

public sealed class ApiLatencyItemView
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Unavailable { get; set; }
    public long Count { get; set; }
    public double? P50Ms { get; set; }
    public double? P95Ms { get; set; }
    public double? P99Ms { get; set; }
    public long ErrorCount { get; set; }
}

public sealed class ApiRouteLatencyItemView
{
    public string Service { get; set; } = "";
    public string Method { get; set; } = "";
    public string Route { get; set; } = "";
    public double P95Ms { get; set; }
    public double Count { get; set; }
}

public sealed class ValidatorOutcomeSnapshotView
{
    public string Name { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public int IssueCount { get; set; }
}

public sealed class MetricsDurationPoint
{
    public Guid RunId { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public double E2eDurationSeconds { get; set; }
    public double? PatientsPerMinute { get; set; }
    public int ScenarioVersion { get; set; } = 1;
}

public sealed class MetricsServiceHealthItem
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hint { get; set; } = "";
    public double? SlowMs { get; set; }
    public bool Unavailable { get; set; }
}

public sealed class MetricsScenarioCardViewModel
{
    public Guid ScenarioId { get; set; }
    public string Name { get; set; } = "";
    public string? SetupSummary { get; set; }
    public int RunCount { get; set; }
    public int ScenarioVersion { get; set; } = 1;
    public bool VersionChanged { get; set; }
    public string Outcome { get; set; } = "";
    public double LastE2eSeconds { get; set; }
    public double? LastPatientsPerMinute { get; set; }
    public bool LastStagesUnavailable { get; set; }
    public bool LastStagesIncomplete { get; set; }
    public bool GotSlower { get; set; }
    public DateTimeOffset? LastFinishedAt { get; set; }
    public Guid? LastRunId { get; set; }
    public IReadOnlyList<double> Sparkline { get; set; } = [];
}

public sealed class MetricsDashboardViewModel
{
    public Guid? LastRunId { get; set; }
    public Guid? LastRunScenarioId { get; set; }
    public double LastRunE2eSeconds { get; set; }
    public double? LastRunPatientsPerMinute { get; set; }
    public bool LastRunStagesUnavailable { get; set; }
    public bool LastRunStagesIncomplete { get; set; }
    public int RegressionFlagCount { get; set; }
    public double? FleetPatientsPerMinute { get; set; }
    public int ScenarioCount { get; set; }
    public int RecentRunCount { get; set; }
    public IReadOnlyList<MetricsServiceHealthItem> Services { get; set; } = [];
    public IReadOnlyList<MetricsScenarioCardViewModel> ScenarioCards { get; set; } = [];
    public IReadOnlyList<MetricsRunListItem> Runs { get; set; } = [];
    public PaginationMetadata Metadata { get; set; } = new();
    public IReadOnlyList<TestScenarioDefinition> MetricsScenarios { get; set; } = [];
    public IReadOnlyList<MetricsDurationPoint> DurationTrend { get; set; } = [];
}

public sealed class MetricsScenarioHistoryViewModel
{
    public Guid ScenarioId { get; set; }
    public string Name { get; set; } = "";
    public string? SetupSummary { get; set; }
    public int CurrentVersion { get; set; } = 1;
    public bool HasVersionChange { get; set; }
    public IReadOnlyList<MetricsDurationPoint> DurationTrend { get; set; } = [];
    public IReadOnlyList<MetricsRunListItem> Runs { get; set; } = [];
}

public sealed class MetricsCompareViewModel
{
    public MetricsRunDetailViewModel Left { get; set; } = new();
    public MetricsRunDetailViewModel Right { get; set; } = new();
}

/// <summary>
/// What the resource cache did during a run. Scoped by the run window rather than by facility,
/// because the cache is shared across facilities within a service.
/// </summary>
public sealed class ResourceCacheView
{
    public bool Unavailable { get; set; } = true;

    /// <summary>
    /// Hits as a percentage of reads that found something. The number that says whether the cache
    /// is earning its place.
    /// </summary>
    public double? HitRatioPercent { get; set; }

    public double? HitCount { get; set; }
    public double? FallbackCount { get; set; }
    public double? ReadP95Ms { get; set; }

    /// <summary>
    /// How long callers blocked on the durability barrier: the only part of the durable write that
    /// is not overlapped with other work.
    /// </summary>
    public double? DrainWaitP95Ms { get; set; }

    public double? DurableWriteP95Ms { get; set; }
    public double? QueueWaitP95Ms { get; set; }
    public double? PeakQueueDepth { get; set; }
    public double? WriteExhaustedCount { get; set; }

    /// <summary>
    /// True when measure evaluation's own reads were not recorded for the run: an older run, or a
    /// MeasureEval that was not exporting them.
    /// </summary>
    public bool EvaluationUnavailable { get; set; } = true;

    /// <summary>
    /// Measure evaluation's reads Redis answered, as a percentage of its reads that found something.
    /// The combined ratio is dominated by Normalization, which reads keys moments after writing them.
    /// </summary>
    public double? EvaluationHitRatioPercent { get; set; }

    public double? EvaluationHitCount { get; set; }
    public double? EvaluationFallbackCount { get; set; }

    /// <summary>Evaluation reads that found nothing in either store: patients evaluated on no data.</summary>
    public double? EvaluationEmptyCount { get; set; }

    public double? EvaluationMissCount { get; set; }

    /// <summary>Redis held fewer resources than durable storage: a partial entry the check caught.</summary>
    public double? EvaluationPartialCount { get; set; }

    public double? EvaluationUnavailableCount { get; set; }
}
