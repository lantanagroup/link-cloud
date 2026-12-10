using Automation.UI.Services.Persistence;
using LantanaGroup.Link.Automation.Link.Helpers;
using LantanaGroup.Link.Shared.Application.Models.Configs;
using Microsoft.Extensions.Options;

namespace Automation.UI.Services;

public interface IRunMetricsSnapshotService
{
    Task<AutomationRunMetricsDocument?> CaptureAsync(RunMetricsCaptureInput input, CancellationToken cancellationToken = default);
}

public sealed record RunMetricsCaptureInput(
    Guid RunId,
    Guid? ScenarioId,
    string ScenarioName,
    string? BenchmarkKey,
    bool IsMetricsRun,
    string Outcome,
    string FacilityId,
    string ReportId,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int Seed,
    int PatientCount,
    int ResourcesPerPatientMin,
    int ResourcesPerPatientMax,
    int ManifestResourceCount,
    IReadOnlyList<PipelineSummarySnapshotBuilder.ValidatorResultSnapshot> Validators,
    int? TargetDurationSeconds = null,
    int? Concurrency = null,
    IReadOnlyList<string>? Measures = null,
    Guid? QueryPlanTemplateId = null,
    Guid? NormalizationSuiteId = null,
    long? GenerationDurationMs = null,
    DateTime? ReportCreatedAt = null,
    DateTime? SubmittedAt = null,
    IReadOnlyList<string>? MeasureTemplateIds = null,
    IReadOnlyList<string>? MeasureBundleJsons = null,
    IReadOnlyList<string>? PatientShapeKeys = null);

public sealed class RunMetricsSnapshotService : IRunMetricsSnapshotService
{
    // Query Dispatch meters only fire on the scheduled discharge job, which adhoc
    // metrics runs never execute. Leave that service's OTEL instruments in place
    // for Grafana; do not show an always-empty step here.
    internal static readonly StageQuery[] StageHistograms =
    [
        new("acquisition", "link_data_acq_query_duration_milliseconds", null, null, null),
        new("normalization", "link_normalization_duration_milliseconds", null, null, null),
        new("measureeval", "link_measureeval_eval_duration_milliseconds", "link_measureeval_eval_count", "outcome", "failure"),
        new("validation", "link_validation_validate_duration_milliseconds", "link_validation_counter", "validation_outcome", "Failed"),
        new("submission", "link_submission_upload_duration_milliseconds", "link_submission_upload_count", "outcome", "failure")
    ];

    /// <param name="Stage">The stage's key in the run document.</param>
    /// <param name="HistogramBase">The exported duration histogram, without its _bucket/_count suffix.</param>
    /// <param name="ErrorCounter">The counter that also counts failures, or null when the stage has none.</param>
    /// <param name="ErrorLabel">
    /// The exported label that carries the outcome. Not every service names it "outcome": Validation
    /// tags its counter validation.outcome, and a filter on the wrong label matches nothing.
    /// </param>
    /// <param name="ErrorOutcome">The label value that marks a failure.</param>
    internal readonly record struct StageQuery(
        string Stage,
        string HistogramBase,
        string? ErrorCounter,
        string? ErrorLabel,
        string? ErrorOutcome);

    internal enum ProcessRuntimeKind
    {
        DotNet,
        Jvm
    }

    internal readonly record struct ProcessUtilizationQuery(
        string Key,
        string Name,
        string Hint,
        string ExportedJob,
        ProcessRuntimeKind Runtime);

    /// <summary>
    /// The job label MeasureEval's telemetry is exported under. Its process and cache-read queries
    /// both filter on it, so they must agree.
    /// </summary>
    internal const string MeasureEvalExportedJob = "measureeval";

    // Process RSS/CPU is not facility-scoped. The lookback is the pipeline window
    // (report created → ABS submit), which is accurate when one metrics run is in flight.
    internal static readonly ProcessUtilizationQuery[] ProcessUtilizationQueries =
    [
        new("acquisition", "Data Acquisition", "API process", "DataAcquisition", ProcessRuntimeKind.DotNet),
        new("acquisition-worker", "Data Acquisition worker", "FHIR query worker", "DataAcquisitionWorker", ProcessRuntimeKind.DotNet),
        new("normalization", "Normalization", "Cleaning and reshaping FHIR", "Normalization", ProcessRuntimeKind.DotNet),
        new("report", "Report", "Report store and schedule", "Report", ProcessRuntimeKind.DotNet),
        new("measureeval", "Measure Evaluation", "Running the measure", MeasureEvalExportedJob, ProcessRuntimeKind.Jvm),
        new("validation", "Validation", "Checking the measure report", "ValidationService", ProcessRuntimeKind.Jvm),
        new("submission", "Submission", "Uploading the report package", "Submission", ProcessRuntimeKind.DotNet)
    ];

    // The acquisition worker has no real API (only /health and an info endpoint), so it is
    // left out of API response time and the slowest-endpoints table.
    internal static readonly string[] NoApiExportedJobs = ["DataAcquisitionWorker", "DataAcquisition.AcquisitionWorker"];

    internal static bool HasApi(string? exportedJobOrKey) =>
        !string.IsNullOrWhiteSpace(exportedJobOrKey)
        && !string.Equals(exportedJobOrKey, "acquisition-worker", StringComparison.OrdinalIgnoreCase)
        && !NoApiExportedJobs.Contains(exportedJobOrKey, StringComparer.OrdinalIgnoreCase);

    internal static IEnumerable<ProcessUtilizationQuery> ApiLatencyQueries =>
        ProcessUtilizationQueries.Where(q => HasApi(q.Key) && HasApi(q.ExportedJob));

    private readonly IRunMetricsStore _store;
    private readonly IMetricsBenchmarkStore _benchmarks;
    private readonly IPrometheusHistogramClient _prometheus;
    private readonly IAutomationUiMetrics _metrics;
    private readonly TelemetrySettings _telemetry;
    private readonly TimeProvider _time;
    private readonly ILogger<RunMetricsSnapshotService> _logger;

    public RunMetricsSnapshotService(
        IRunMetricsStore store,
        IPrometheusHistogramClient prometheus,
        IAutomationUiMetrics metrics,
        IOptions<TelemetrySettings> telemetry,
        ILogger<RunMetricsSnapshotService> logger,
        TimeProvider? time = null,
        IMetricsBenchmarkStore? benchmarks = null)
    {
        _store = store;
        _prometheus = prometheus;
        _metrics = metrics;
        _telemetry = telemetry.Value;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _benchmarks = benchmarks ?? new NullBenchmarkStore();
    }

    public async Task<AutomationRunMetricsDocument?> CaptureAsync(RunMetricsCaptureInput input, CancellationToken cancellationToken = default)
    {
        if (!input.IsMetricsRun)
            return null;

        var window = ResolvePipelineWindow(input.StartedAt, input.FinishedAt, input.ReportCreatedAt, input.SubmittedAt);
        var e2eSeconds = Math.Max(0, (window.FinishedAt - window.StartedAt).TotalSeconds);
        var wait = ResolvePrometheusWait();
        var endpoint = _telemetry.PrometheusQueryEndpoint?.Trim();
        var stagesUnavailable = string.IsNullOrWhiteSpace(endpoint);
        var resourceCache = new ResourceCacheSnapshot();
        var stages = StageHistograms.ToDictionary(
            s => s.Stage,
            _ => new StageLatencySnapshot { Unavailable = true },
            StringComparer.Ordinal);
        var utilization = ProcessUtilizationQueries.ToDictionary(
            s => s.Key,
            _ => new ProcessUtilizationSnapshot { Unavailable = true },
            StringComparer.Ordinal);
        var apiLatency = ProcessUtilizationQueries.ToDictionary(
            s => s.Key,
            _ => new ApiLatencySnapshot { Unavailable = true },
            StringComparer.Ordinal);
        List<ApiRouteLatencySnapshot> slowestRoutes = [];

        if (!string.IsNullOrWhiteSpace(endpoint))
        {
            try
            {
                if (!await _prometheus.IsReachableAsync(cancellationToken))
                {
                    _logger.LogWarning(
                        "Prometheus is not reachable at {Endpoint} for metrics run {RunId} facility {FacilityId}; persisting wall-clock snapshot without step timings.",
                        endpoint,
                        input.RunId,
                        input.FacilityId);
                    stagesUnavailable = true;
                }
                else
                {
                    await DelayAsync(wait, cancellationToken);
                    var evaluationTime = _time.GetUtcNow();
                    var lookbackSeconds = ResolveUtilizationLookbackSeconds(
                        (evaluationTime - window.StartedAt).TotalSeconds);
                    await QueryStagesAsync(stages, input.FacilityId, evaluationTime, lookbackSeconds, cancellationToken);

                    // Later pipeline steps often export after Data Acquisition. One extra
                    // OTEL interval is enough for short adhoc runs without stretching every capture.
                    if (AreStagesIncomplete(stages))
                    {
                        _logger.LogInformation(
                            "Some pipeline steps were missing for metrics run {RunId}; waiting once more for Prometheus.",
                            input.RunId);
                        await DelayAsync(wait, cancellationToken);
                        evaluationTime = _time.GetUtcNow();
                        lookbackSeconds = ResolveUtilizationLookbackSeconds(
                            (evaluationTime - window.StartedAt).TotalSeconds);
                        await QueryStagesAsync(stages, input.FacilityId, evaluationTime, lookbackSeconds, cancellationToken, missingOnly: true);
                    }

                    var anyStage = stages.Values.Any(s => !s.Unavailable);
                    stagesUnavailable = !anyStage;
                    if (stagesUnavailable)
                    {
                        _logger.LogWarning(
                            "Prometheus at {Endpoint} had no step timings for metrics run {RunId} facility {FacilityId}.",
                            endpoint,
                            input.RunId,
                            input.FacilityId);
                    }

                    resourceCache = await QueryResourceCacheAsync(lookbackSeconds, evaluationTime, cancellationToken);

                    // Query at now (after the wait) with a lookback that still covers the run.
                    // Evaluating at FinishedAt misses OTEL samples that have not been scraped yet;
                    // a lookback of only e2eSeconds at now covers the idle wait instead of the run.
                    foreach (var processQuery in ProcessUtilizationQueries)
                    {
                        utilization[processQuery.Key] = await QueryProcessUtilizationAsync(
                            processQuery,
                            lookbackSeconds,
                            evaluationTime,
                            cancellationToken);
                        if (HasApi(processQuery.Key) && HasApi(processQuery.ExportedJob))
                        {
                            apiLatency[processQuery.Key] = await QueryApiLatencyAsync(
                                processQuery,
                                lookbackSeconds,
                                evaluationTime,
                                cancellationToken);
                        }
                    }

                    slowestRoutes = await QuerySlowestApiRoutesAsync(
                        lookbackSeconds,
                        evaluationTime,
                        cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Prometheus enrichment failed for metrics run {RunId} at {Endpoint} facility {FacilityId}; persisting wall-clock snapshot.",
                    input.RunId,
                    endpoint,
                    input.FacilityId);
                stagesUnavailable = true;
            }
        }

        if (stagesUnavailable)
            _metrics.IncrementSnapshotMissing();

        var document = new AutomationRunMetricsDocument
        {
            RunId = input.RunId,
            ScenarioId = input.ScenarioId,
            ScenarioName = input.ScenarioName,
            BenchmarkKey = input.BenchmarkKey,
            FacilityId = input.FacilityId,
            ReportId = input.ReportId,
            StartedAt = window.StartedAt,
            FinishedAt = window.FinishedAt,
            CreatedAt = _time.GetUtcNow(),
            Outcome = input.Outcome,
            PatientCount = input.PatientCount,
            ResourcesPerPatientMin = input.ResourcesPerPatientMin,
            ResourcesPerPatientMax = input.ResourcesPerPatientMax,
            Thetis = new ThetisRevisionSnapshot
            {
                Generator = "thetis",
                Source = ThetisRevision.ResolveSource(),
                GitSha = ThetisRevision.TryGetGitSha(),
                AssemblyInformationalVersion = ThetisRevision.TryGetAssemblyInformationalVersion(),
                Seed = input.Seed,
                DurationMs = input.GenerationDurationMs ?? 0
            },
            PrometheusWaitMs = (long)wait.TotalMilliseconds,
            Stages = stages,
            ResourceCache = resourceCache,
            ProcessUtilization = utilization,
            ApiLatency = apiLatency,
            SlowestApiRoutes = slowestRoutes,
            Throughput = new ThroughputSnapshot
            {
                PatientsPerMinute = e2eSeconds > 0 ? input.PatientCount / (e2eSeconds / 60.0) : 0,
                ResourcesPerSecond = e2eSeconds > 0 ? input.ManifestResourceCount / e2eSeconds : 0
            },
            E2eDurationSeconds = e2eSeconds,
            SetupSummary = MetricsScenarioFingerprint.Describe(
                input.PatientCount,
                input.Seed,
                input.ResourcesPerPatientMin,
                input.ResourcesPerPatientMax,
                input.Concurrency),
            ScenarioFingerprint = MetricsScenarioFingerprint.Compute(
                input.PatientCount,
                input.Seed,
                input.ResourcesPerPatientMin,
                input.ResourcesPerPatientMax,
                input.Concurrency,
                input.BenchmarkKey,
                input.Measures,
                ThetisRevision.TryGetGitSha(),
                input.QueryPlanTemplateId,
                input.NormalizationSuiteId,
                input.MeasureTemplateIds,
                MetricsScenarioFingerprint.HashMeasureBundles(input.MeasureBundleJsons),
                ThetisRevision.TryGetAssemblyInformationalVersion(),
                input.PatientShapeKeys),
            Validators = input.Validators.Select(v => new ValidatorOutcomeSnapshot
            {
                Name = v.Name,
                Outcome = v.Outcome,
                IssueCount = v.IssueCount
            }).ToList()
        };

        AutomationMetricsBenchmarkDocument? benchmark = null;
        if (!string.IsNullOrWhiteSpace(input.BenchmarkKey))
            benchmark = await _benchmarks.GetAsync(input.BenchmarkKey, cancellationToken);

        AutomationRunMetricsDocument? previous = null;
        if (input.ScenarioId is Guid scenarioId && scenarioId != Guid.Empty)
        {
            var previousAny = await _store.GetPreviousAsync(
                scenarioId,
                window.FinishedAt,
                input.RunId,
                cancellationToken);
            document.ScenarioVersion = MetricsScenarioFingerprint.NextVersion(
                previousAny?.ScenarioFingerprint,
                previousAny?.ScenarioVersion ?? 1,
                document.ScenarioFingerprint ?? "");

            previous = await _store.GetPreviousSucceededSameFingerprintAsync(
                scenarioId,
                document.ScenarioFingerprint ?? "",
                window.FinishedAt,
                input.RunId,
                cancellationToken) ?? await _store.GetPreviousSucceededAsync(
                scenarioId,
                window.FinishedAt,
                input.RunId,
                cancellationToken);
            if (previous != null && !MetricsBenchmarkEvaluator.IsFullBaseline(previous))
            {
                var recent = await _store.ListRecentSucceededSameFingerprintAsync(
                    scenarioId,
                    document.ScenarioFingerprint ?? "",
                    window.FinishedAt,
                    input.RunId,
                    MetricsBenchmarkEvaluator.BaselineLookback,
                    cancellationToken);
                previous = MetricsBenchmarkEvaluator.SelectBaseline(recent);
            }
        }

        var evaluation = MetricsBenchmarkEvaluator.Evaluate(
            document,
            benchmark,
            input.TargetDurationSeconds,
            previous);
        document.Benchmark = new BenchmarkResultSnapshot
        {
            Key = evaluation.Key,
            Pass = evaluation.Pass,
            Violations = evaluation.Violations.ToList()
        };
        document.Regression = new RegressionResultSnapshot
        {
            PreviousRunId = evaluation.PreviousRunId,
            Flags = evaluation.RegressionFlags.ToList()
        };

        await _store.UpsertAsync(document, cancellationToken);
        _logger.LogInformation(
            "Persisted automation_run_metrics for run {RunId} (stagesUnavailable={Unavailable}, benchmarkPass={Pass})",
            input.RunId,
            stagesUnavailable,
            evaluation.Pass);
        return document;
    }

    private sealed class NullBenchmarkStore : IMetricsBenchmarkStore
    {
        public Task UpsertAsync(AutomationMetricsBenchmarkDocument document, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<AutomationMetricsBenchmarkDocument?> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult<AutomationMetricsBenchmarkDocument?>(null);

        public Task<(IReadOnlyList<AutomationMetricsBenchmarkDocument> Records, long TotalCount)> ListPageAsync(
            int pageNumber, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(((IReadOnlyList<AutomationMetricsBenchmarkDocument>)[], 0L));
    }

    private async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        if (delay <= TimeSpan.Zero)
            return;

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timer = _time.CreateTimer(_ => completion.TrySetResult(), null, delay, Timeout.InfiniteTimeSpan);
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        await completion.Task;
    }

    /// <summary>
    /// Metrics total time is report created → ABS submit, not execute-start through
    /// cleanup or the Prometheus wait.
    /// </summary>
    public static (DateTimeOffset StartedAt, DateTimeOffset FinishedAt) ResolvePipelineWindow(
        DateTimeOffset runStartedAt,
        DateTimeOffset runFinishedAt,
        DateTime? reportCreatedAt,
        DateTime? submittedAt)
    {
        if (reportCreatedAt is DateTime created && submittedAt is DateTime submitted)
        {
            var start = AsUtc(created);
            var end = AsUtc(submitted);
            if (end > start)
                return (start, end);
        }

        return (runStartedAt, runFinishedAt);
    }

    private static DateTimeOffset AsUtc(DateTime value) =>
        value.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
            : new DateTimeOffset(value.ToUniversalTime());

    public static TimeSpan ResolvePrometheusWait()
    {
        var exportMs = 60_000;
        var env = Environment.GetEnvironmentVariable("OTEL_METRIC_EXPORT_INTERVAL");
        if (!string.IsNullOrWhiteSpace(env) && int.TryParse(env, out var parsed) && parsed > 0)
            exportMs = parsed;

        const int scrapeMs = 10_000;
        return TimeSpan.FromMilliseconds(exportMs + scrapeMs + 1_000);
    }

    internal static int ResolveUtilizationLookbackSeconds(double seconds) =>
        Math.Clamp((int)Math.Ceiling(Math.Max(0, seconds)), 30, 3600);

    internal static bool AreStagesIncomplete(IReadOnlyDictionary<string, StageLatencySnapshot> stages)
    {
        var recorded = stages.Values.Count(s => !s.Unavailable);
        return recorded > 0 && recorded < StageHistograms.Length;
    }

    private async Task QueryStagesAsync(
        Dictionary<string, StageLatencySnapshot> stages,
        string facilityId,
        DateTimeOffset evaluationTime,
        int windowSeconds,
        CancellationToken cancellationToken,
        bool missingOnly = false)
    {
        foreach (var stageQuery in StageHistograms)
        {
            if (missingOnly
                && stages.TryGetValue(stageQuery.Stage, out var existing)
                && !existing.Unavailable)
                continue;

            stages[stageQuery.Stage] = await QueryStageAsync(
                stageQuery, facilityId, windowSeconds, evaluationTime, cancellationToken);
        }
    }

    internal static string StageCountQuery(string histogramBase, string facility, int windowSeconds) =>
        $"sum(increase({histogramBase}_count{{facility_id=\"{facility}\"}}[{windowSeconds}s]))";

    internal static string StageQuantileQuery(string histogramBase, string facility, int windowSeconds, string quantile) =>
        $"histogram_quantile({quantile}, sum by (le) (increase({histogramBase}_bucket{{facility_id=\"{facility}\"}}[{windowSeconds}s])))";

    internal static string StageErrorQuery(string errorCounter,
                                           string errorLabel,
                                           string facility,
                                           string errorOutcome,
                                           int windowSeconds) =>
        $"sum(increase({PromCounter(errorCounter)}{{facility_id=\"{facility}\",{errorLabel}=\"{errorOutcome}\"}}[{windowSeconds}s]))";

    /// <summary>
    /// The name a counter is exported under: the instrument name plus <c>_total</c>.
    /// </summary>
    /// <remarks>
    /// The collector's Prometheus exporter runs with <c>add_metric_suffixes</c> on, the same setting that
    /// puts <c>_milliseconds</c> on the histograms, and it appends <c>_total</c> to every monotonic sum. A
    /// query for the bare instrument name matches nothing, and an empty result reads as a confident zero.
    /// </remarks>
    internal static string PromCounter(string counter) =>
        counter.EndsWith("_total", StringComparison.Ordinal) ? counter : counter + "_total";

    // No facility filter: the resource cache is shared across facilities within a service and its
    // instruments carry no facility tag, so the run window is the scope.
    internal static string CacheReadCountQuery(string outcome, int windowSeconds) =>
        $"sum(increase(link_resource_cache_read_duration_milliseconds_count{{cache_outcome=\"{outcome}\"}}[{windowSeconds}s]))";

    /// <summary>One service's cache reads with the given outcome.</summary>
    internal static string CacheReadCountQuery(string outcome, int windowSeconds, string exportedJob) =>
        $"sum(increase(link_resource_cache_read_duration_milliseconds_count{{exported_job=\"{EscapePromLabel(exportedJob)}\",cache_outcome=\"{outcome}\"}}[{windowSeconds}s]))";

    /// <summary>
    /// One service's fallback reads for one reason, tagged <c>cache.fallback.reason</c>: miss,
    /// partial or unavailable. Every reader in both runtimes emits it; the caller picks the service.
    /// </summary>
    internal static string CacheFallbackReasonCountQuery(string reason, int windowSeconds, string exportedJob) =>
        $"sum(increase(link_resource_cache_read_duration_milliseconds_count{{exported_job=\"{EscapePromLabel(exportedJob)}\",cache_outcome=\"fallback\",cache_fallback_reason=\"{reason}\"}}[{windowSeconds}s]))";

    internal static string CacheQuantileQuery(string histogramBase, string labels, int windowSeconds, string quantile) =>
        $"histogram_quantile({quantile}, sum by (le) (increase({histogramBase}_bucket{labels}[{windowSeconds}s])))";

    internal static string CacheCounterQuery(string counter, string outcome, int windowSeconds) =>
        $"sum(increase({PromCounter(counter)}{{cache_outcome=\"{outcome}\"}}[{windowSeconds}s]))";

    internal static string CachePeakQueueDepthQuery(int windowSeconds) =>
        $"max(max_over_time(link_resource_cache_queue_depth[{windowSeconds}s]))";

    internal static string StageRawCountQuery(string histogramBase, string facility) =>
        $"sum({histogramBase}_count{{facility_id=\"{facility}\"}})";

    internal static string StageRawCountOffsetQuery(string histogramBase, string facility, int windowSeconds) =>
        $"sum({histogramBase}_count{{facility_id=\"{facility}\"}} offset {windowSeconds}s)";

    internal static string StageRawQuantileQuery(string histogramBase, string facility, string quantile) =>
        $"histogram_quantile({quantile}, sum by (le) ({histogramBase}_bucket{{facility_id=\"{facility}\"}}))";

    internal static string StageRawErrorQuery(string errorCounter,
                                              string errorLabel,
                                              string facility,
                                              string errorOutcome) =>
        $"sum({PromCounter(errorCounter)}{{facility_id=\"{facility}\",{errorLabel}=\"{errorOutcome}\"}})";

    internal static string StageRawErrorOffsetQuery(string errorCounter,
                                                    string errorLabel,
                                                    string facility,
                                                    string errorOutcome,
                                                    int windowSeconds) =>
        $"sum({PromCounter(errorCounter)}{{facility_id=\"{facility}\",{errorLabel}=\"{errorOutcome}\"}} offset {windowSeconds}s)";

    internal readonly record struct StageCounterReading(double? Delta, double? Current, double? Before);

    internal enum StageHistogramSource
    {
        None,
        Increase,
        Cumulative
    }

    /// <summary>
    /// A new facility series is often scraped once, already at its final value, and then
    /// stays flat. increase() is 0 for that series no matter how long we wait, so the
    /// cumulative histogram is the run. A facility that already had observations at the
    /// start of the lookback stays on increase() so earlier reports stay out of this run.
    /// </summary>
    internal static StageHistogramSource ChooseHistogram(StageCounterReading reading)
    {
        var seriesIsNew = reading.Before is null or <= 0;
        if (seriesIsNew && reading.Current is > 0)
            return StageHistogramSource.Cumulative;

        if (reading.Delta is > 0)
            return StageHistogramSource.Increase;

        return StageHistogramSource.None;
    }

    internal static double ObservedCount(StageCounterReading reading, StageHistogramSource source) =>
        source switch
        {
            StageHistogramSource.Cumulative => reading.Current ?? 0,
            StageHistogramSource.Increase => reading.Delta ?? 0,
            _ => 0
        };

    internal static string DotNetPeakMemoryQuery(string exportedJob, int windowSeconds) =>
        $"max(max_over_time(process_memory_usage_bytes{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[{windowSeconds}s]))";

    internal static string DotNetAvgMemoryQuery(string exportedJob, int windowSeconds) =>
        $"avg(avg_over_time(process_memory_usage_bytes{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[{windowSeconds}s]))";

    internal static string DotNetAvgCpuCoresQuery(string exportedJob, int windowSeconds) =>
        $"sum(increase(process_cpu_time_seconds_total{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[{windowSeconds}s])) / {windowSeconds}";

    internal static string DotNetPeakCpuCoresQuery(string exportedJob, int windowSeconds) =>
        $"max_over_time(sum(rate(process_cpu_time_seconds_total{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[30s]))[{windowSeconds}s:10s])";

    internal static string DotNetCpuCountQuery(string exportedJob) =>
        $"avg(process_cpu_count{{exported_job=\"{EscapePromLabel(exportedJob)}\"}})";

    internal static string JvmPeakHeapQuery(string exportedJob, int windowSeconds) =>
        $"sum(max_over_time(jvm_memory_used_bytes{{exported_job=\"{EscapePromLabel(exportedJob)}\",jvm_memory_type=\"heap\"}}[{windowSeconds}s]))";

    internal static string JvmAvgHeapQuery(string exportedJob, int windowSeconds) =>
        $"sum(avg_over_time(jvm_memory_used_bytes{{exported_job=\"{EscapePromLabel(exportedJob)}\",jvm_memory_type=\"heap\"}}[{windowSeconds}s]))";

    internal static string JvmAvgCpuRatioQuery(string exportedJob, int windowSeconds) =>
        $"avg_over_time(jvm_cpu_recent_utilization_ratio{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[{windowSeconds}s])";

    internal static string JvmPeakCpuRatioQuery(string exportedJob, int windowSeconds) =>
        $"max_over_time(jvm_cpu_recent_utilization_ratio{{exported_job=\"{EscapePromLabel(exportedJob)}\"}}[{windowSeconds}s])";

    internal static string JvmCpuCountQuery(string exportedJob) =>
        $"avg(jvm_cpu_count{{exported_job=\"{EscapePromLabel(exportedJob)}\"}})";

    internal const string HttpRouteExclude = "/health|/api/health|/hubs/.*";

    internal static string HttpCountQuery(string exportedJob, int windowSeconds) =>
        $"sum(increase(http_server_request_duration_seconds_count{{exported_job=\"{EscapePromLabel(exportedJob)}\",http_route!~\"{HttpRouteExclude}\"}}[{windowSeconds}s]))";

    internal static string HttpErrorCountQuery(string exportedJob, int windowSeconds) =>
        $"sum(increase(http_server_request_duration_seconds_count{{exported_job=\"{EscapePromLabel(exportedJob)}\",http_response_status_code=~\"5..\"}}[{windowSeconds}s]))";

    internal static string HttpQuantileQuery(string exportedJob, int windowSeconds, string quantile) =>
        $"histogram_quantile({quantile}, sum by (le) (increase(http_server_request_duration_seconds_bucket{{exported_job=\"{EscapePromLabel(exportedJob)}\",http_route!~\"{HttpRouteExclude}\"}}[{windowSeconds}s])))";

    internal static string HttpSlowestRoutesQuery(int windowSeconds) =>
        $"histogram_quantile(0.95, sum by (le, exported_job, http_route, http_request_method) (increase(http_server_request_duration_seconds_bucket{{http_route!~\"{HttpRouteExclude}\"}}[{windowSeconds}s])))";

    internal static string HttpRouteCountQuery(int windowSeconds) =>
        $"sum by (exported_job, http_route, http_request_method) (increase(http_server_request_duration_seconds_count{{http_route!~\"{HttpRouteExclude}\"}}[{windowSeconds}s]))";

    private async Task<ApiLatencySnapshot> QueryApiLatencyAsync(
        ProcessUtilizationQuery process,
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        var count = await _prometheus.QueryScalarAsync(
            HttpCountQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken);
        if (count is null or <= 0)
            return new ApiLatencySnapshot { Unavailable = true };

        var p50Sec = await _prometheus.QueryScalarAsync(
            HttpQuantileQuery(process.ExportedJob, windowSeconds, "0.50"), evaluationTime, cancellationToken);
        var p95Sec = await _prometheus.QueryScalarAsync(
            HttpQuantileQuery(process.ExportedJob, windowSeconds, "0.95"), evaluationTime, cancellationToken);
        var p99Sec = await _prometheus.QueryScalarAsync(
            HttpQuantileQuery(process.ExportedJob, windowSeconds, "0.99"), evaluationTime, cancellationToken);
        var errors = await _prometheus.QueryScalarAsync(
            HttpErrorCountQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken) ?? 0;

        return new ApiLatencySnapshot
        {
            Unavailable = p50Sec is null && p95Sec is null && p99Sec is null,
            Count = count.Value,
            P50Ms = SecondsToMs(p50Sec),
            P95Ms = SecondsToMs(p95Sec),
            P99Ms = SecondsToMs(p99Sec),
            ErrorCount = Math.Max(0, errors)
        };
    }

    private async Task<List<ApiRouteLatencySnapshot>> QuerySlowestApiRoutesAsync(
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        var p95 = await _prometheus.QueryVectorAsync(
            HttpSlowestRoutesQuery(windowSeconds), evaluationTime, cancellationToken);
        var counts = await _prometheus.QueryVectorAsync(
            HttpRouteCountQuery(windowSeconds), evaluationTime, cancellationToken);
        var countByKey = counts.ToDictionary(RouteKey, s => s.Value, StringComparer.Ordinal);

        return p95
            .Where(s => s.Value > 0 && HasApi(s.ExportedJob) && !string.IsNullOrWhiteSpace(ReadLabel(s, "http_route")))
            .Select(s => new ApiRouteLatencySnapshot
            {
                Service = DisplayNameForJob(s.ExportedJob),
                Method = ReadLabel(s, "http_request_method"),
                Route = ReadLabel(s, "http_route"),
                P95Ms = SecondsToMs(s.Value),
                Count = countByKey.TryGetValue(RouteKey(s), out var n) ? n : 0
            })
            .OrderByDescending(r => r.P95Ms)
            .Take(8)
            .ToList();
    }

    private static string RouteKey(PromSample sample) =>
        $"{sample.ExportedJob}\0{ReadLabel(sample, "http_request_method")}\0{ReadLabel(sample, "http_route")}";

    private static string ReadLabel(PromSample sample, string name) =>
        sample.Labels is not null && sample.Labels.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : "";

    private static string DisplayNameForJob(string exportedJob)
    {
        var match = ProcessUtilizationQueries.FirstOrDefault(q =>
            string.Equals(q.ExportedJob, exportedJob, StringComparison.Ordinal));
        return string.IsNullOrWhiteSpace(match.Name)
            ? LiveProcessUtilizationService.DisplayName(exportedJob)
            : match.Name;
    }

    private static double SecondsToMs(double? seconds) =>
        seconds is null ? 0 : Math.Max(0, seconds.Value * 1000.0);

    private async Task<ProcessUtilizationSnapshot> QueryProcessUtilizationAsync(
        ProcessUtilizationQuery process,
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        if (process.Runtime == ProcessRuntimeKind.Jvm)
            return await QueryJvmUtilizationAsync(process.ExportedJob, windowSeconds, evaluationTime, cancellationToken);

        var peakMemory = await _prometheus.QueryScalarAsync(
            DotNetPeakMemoryQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken);
        var avgMemory = await _prometheus.QueryScalarAsync(
            DotNetAvgMemoryQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken);
        var avgCpu = await _prometheus.QueryScalarAsync(
            DotNetAvgCpuCoresQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken);
        var peakCpu = await _prometheus.QueryScalarAsync(
            DotNetPeakCpuCoresQuery(process.ExportedJob, windowSeconds), evaluationTime, cancellationToken);
        var cpuCount = await _prometheus.QueryScalarAsync(
            DotNetCpuCountQuery(process.ExportedJob), evaluationTime, cancellationToken);

        return ToUtilizationSnapshot(avgCpu, peakCpu, avgMemory, peakMemory, cpuCount);
    }

    private async Task<ProcessUtilizationSnapshot> QueryJvmUtilizationAsync(
        string exportedJob,
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        var peakMemory = await _prometheus.QueryScalarAsync(
            JvmPeakHeapQuery(exportedJob, windowSeconds), evaluationTime, cancellationToken);
        var avgMemory = await _prometheus.QueryScalarAsync(
            JvmAvgHeapQuery(exportedJob, windowSeconds), evaluationTime, cancellationToken);
        var cpuCount = await _prometheus.QueryScalarAsync(
            JvmCpuCountQuery(exportedJob), evaluationTime, cancellationToken) ?? 0;
        var avgRatio = await _prometheus.QueryScalarAsync(
            JvmAvgCpuRatioQuery(exportedJob, windowSeconds), evaluationTime, cancellationToken);
        var peakRatio = await _prometheus.QueryScalarAsync(
            JvmPeakCpuRatioQuery(exportedJob, windowSeconds), evaluationTime, cancellationToken);
        var avgCpu = avgRatio is null || cpuCount <= 0 ? (double?)null : avgRatio.Value * cpuCount;
        var peakCpu = peakRatio is null || cpuCount <= 0 ? (double?)null : peakRatio.Value * cpuCount;

        return ToUtilizationSnapshot(avgCpu, peakCpu, avgMemory, peakMemory, cpuCount);
    }

    private static ProcessUtilizationSnapshot ToUtilizationSnapshot(
        double? avgCpu,
        double? peakCpu,
        double? avgMemory,
        double? peakMemory,
        double? cpuCount)
    {
        if ((avgMemory is null or <= 0) && (peakMemory is null or <= 0)
            && (avgCpu is null or <= 0) && (peakCpu is null or <= 0))
            return new ProcessUtilizationSnapshot { Unavailable = true };

        var avgCores = Math.Max(0, avgCpu ?? 0);
        var peakCores = Math.Max(0, peakCpu ?? avgCpu ?? 0);
        return new ProcessUtilizationSnapshot
        {
            Unavailable = false,
            AvgCpuCores = avgCores,
            PeakCpuCores = peakCores,
            AvgCpuPercent = LiveProcessUtilizationService.ToTaskManagerPercent(avgCores, cpuCount ?? 0),
            PeakCpuPercent = LiveProcessUtilizationService.ToTaskManagerPercent(peakCores, cpuCount ?? 0),
            AvgMemoryBytes = Math.Max(0, avgMemory ?? 0),
            PeakMemoryBytes = Math.Max(0, peakMemory ?? avgMemory ?? 0)
        };
    }

    private async Task<ResourceCacheSnapshot> QueryResourceCacheAsync(
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        async Task<double> Scalar(string query) =>
            await _prometheus.QueryScalarAsync(query, evaluationTime, cancellationToken) ?? 0;

        var hits = await Scalar(CacheReadCountQuery("hit", windowSeconds));
        var fallbacks = await Scalar(CacheReadCountQuery("fallback", windowSeconds));
        var empties = await Scalar(CacheReadCountQuery("empty", windowSeconds));

        if (hits + fallbacks + empties <= 0)
        {
            // Either the run did not touch the cache, or telemetry export is off. Both look the
            // same from here, so say unavailable rather than report a confident zero.
            return new ResourceCacheSnapshot { Unavailable = true };
        }

        var served = hits + fallbacks;

        var snapshot = new ResourceCacheSnapshot
        {
            Unavailable = false,
            HitCount = hits,
            FallbackCount = fallbacks,
            EmptyCount = empties,
            HitRatio = served > 0 ? hits / served : 0,
            ReadP95Ms = await Scalar(CacheQuantileQuery("link_resource_cache_read_duration_milliseconds", string.Empty, windowSeconds, "0.95")),
            DurableWriteP95Ms = await Scalar(CacheQuantileQuery("link_resource_cache_write_duration_milliseconds", "{cache_store=\"blob\"}", windowSeconds, "0.95")),
            QueueWaitP95Ms = await Scalar(CacheQuantileQuery("link_resource_cache_queue_wait_duration_milliseconds", string.Empty, windowSeconds, "0.95")),
            DrainWaitP50Ms = await Scalar(CacheQuantileQuery("link_resource_cache_drain_wait_duration_milliseconds", string.Empty, windowSeconds, "0.50")),
            DrainWaitP95Ms = await Scalar(CacheQuantileQuery("link_resource_cache_drain_wait_duration_milliseconds", string.Empty, windowSeconds, "0.95")),
            PeakQueueDepth = await Scalar(CachePeakQueueDepthQuery(windowSeconds)),
            WriteRetryCount = await Scalar(CacheCounterQuery("link_resource_cache_write_retry_count", "retried", windowSeconds)),
            WriteExhaustedCount = await Scalar(CacheCounterQuery("link_resource_cache_write_retry_count", "exhausted", windowSeconds))
        };

        await AddEvaluationReadsAsync(snapshot, Scalar, windowSeconds);
        return snapshot;
    }

    /// <summary>
    /// Fills in MeasureEval's own cache reads. The combined counts sum every service, and
    /// Normalization reads keys moments after writing them, so its hits hide whether Redis serves
    /// evaluation -- which is the question a Hybrid versus ABS-only comparison has to answer.
    /// </summary>
    private static async Task AddEvaluationReadsAsync(
        ResourceCacheSnapshot snapshot,
        Func<string, Task<double>> scalar,
        int windowSeconds)
    {
        var hits = await scalar(CacheReadCountQuery("hit", windowSeconds, MeasureEvalExportedJob));
        var fallbacks = await scalar(CacheReadCountQuery("fallback", windowSeconds, MeasureEvalExportedJob));
        var empties = await scalar(CacheReadCountQuery("empty", windowSeconds, MeasureEvalExportedJob));

        if (hits + fallbacks + empties <= 0)
        {
            // An image without the metric, or telemetry export off for MeasureEval, looks exactly
            // like this. Leave it unrecorded rather than report 0% served from cache.
            return;
        }

        var served = hits + fallbacks;

        snapshot.EvaluationHitCount = hits;
        snapshot.EvaluationFallbackCount = fallbacks;
        snapshot.EvaluationEmptyCount = empties;
        snapshot.EvaluationHitRatio = served > 0 ? hits / served : 0;
        snapshot.EvaluationMissCount = await scalar(CacheFallbackReasonCountQuery("miss", windowSeconds, MeasureEvalExportedJob));
        snapshot.EvaluationPartialCount = await scalar(CacheFallbackReasonCountQuery("partial", windowSeconds, MeasureEvalExportedJob));
        snapshot.EvaluationUnavailableCount = await scalar(CacheFallbackReasonCountQuery("unavailable", windowSeconds, MeasureEvalExportedJob));
    }

    private async Task<StageLatencySnapshot> QueryStageAsync(
        StageQuery stage,
        string facilityId,
        int windowSeconds,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        var facility = EscapePromLabel(facilityId);
        var duration = await ReadCounterAsync(
            StageCountQuery(stage.HistogramBase, facility, windowSeconds),
            StageRawCountQuery(stage.HistogramBase, facility),
            StageRawCountOffsetQuery(stage.HistogramBase, facility, windowSeconds),
            evaluationTime,
            cancellationToken);
        var source = ChooseHistogram(duration);
        if (source == StageHistogramSource.None)
            return new StageLatencySnapshot { Unavailable = true };

        var p50 = await _prometheus.QueryScalarAsync(
            StageQuantile(stage.HistogramBase, facility, windowSeconds, "0.50", source), evaluationTime, cancellationToken);
        var p95 = await _prometheus.QueryScalarAsync(
            StageQuantile(stage.HistogramBase, facility, windowSeconds, "0.95", source), evaluationTime, cancellationToken);
        var p99 = await _prometheus.QueryScalarAsync(
            StageQuantile(stage.HistogramBase, facility, windowSeconds, "0.99", source), evaluationTime, cancellationToken);

        double errorCount = 0;
        if (!string.IsNullOrWhiteSpace(stage.ErrorCounter) &&
            !string.IsNullOrWhiteSpace(stage.ErrorLabel) &&
            !string.IsNullOrWhiteSpace(stage.ErrorOutcome))
        {
            var outcome = EscapePromLabel(stage.ErrorOutcome);
            var errors = await ReadCounterAsync(
                StageErrorQuery(stage.ErrorCounter, stage.ErrorLabel, facility, outcome, windowSeconds),
                StageRawErrorQuery(stage.ErrorCounter, stage.ErrorLabel, facility, outcome),
                StageRawErrorOffsetQuery(stage.ErrorCounter, stage.ErrorLabel, facility, outcome, windowSeconds),
                evaluationTime,
                cancellationToken);
            errorCount = ObservedCount(errors, ChooseHistogram(errors));
        }

        return new StageLatencySnapshot
        {
            Unavailable = p50 is null && p95 is null && p99 is null,
            Count = ObservedCount(duration, source),
            P50Ms = p50 ?? 0,
            P95Ms = p95 ?? 0,
            P99Ms = p99 ?? 0,
            ErrorCount = Math.Max(0, errorCount)
        };
    }

    private static string StageQuantile(
        string histogramBase,
        string facility,
        int windowSeconds,
        string quantile,
        StageHistogramSource source) =>
        source == StageHistogramSource.Cumulative
            ? StageRawQuantileQuery(histogramBase, facility, quantile)
            : StageQuantileQuery(histogramBase, facility, windowSeconds, quantile);

    private async Task<StageCounterReading> ReadCounterAsync(
        string deltaQuery,
        string currentQuery,
        string beforeQuery,
        DateTimeOffset evaluationTime,
        CancellationToken cancellationToken)
    {
        var delta = await _prometheus.QueryScalarAsync(deltaQuery, evaluationTime, cancellationToken);
        var current = await _prometheus.QueryScalarAsync(currentQuery, evaluationTime, cancellationToken);
        var before = await _prometheus.QueryScalarAsync(beforeQuery, evaluationTime, cancellationToken);
        return new StageCounterReading(delta, current, before);
    }

    private static string EscapePromLabel(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}
