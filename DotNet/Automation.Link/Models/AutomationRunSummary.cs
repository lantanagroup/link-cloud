namespace LantanaGroup.Link.Automation.Link.Models;

public class AutomationRunSummary
{
    public Guid RunId { get; set; }
    public string RunName { get; set; } = string.Empty;
    public AutomationScenarioKind Scenario { get; set; }
    public string SelectedMeasure { get; set; } = string.Empty;
    public int PatientCount { get; set; }
    public int ResourcesPerPatient { get; set; }
    public int Seed { get; set; }
    /// <summary>
    /// When true, this Automation run minted X-Metrics-Mode=performance at the report origin.
    /// </summary>
    public bool IsMetricsRun { get; set; }
    public AutomationRunStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? Error { get; set; }
    /// <summary>Short note of what this run kept or removed. Empty when both cleanup settings are off.</summary>
    public string? RetentionNotice { get; set; }
    /// <summary>Who started the run (Admin.BFF user email or id). Sent as the audit initiator on background service calls.</summary>
    public string? InitiatedById { get; set; }
    public string? InitiatedByName { get; set; }
    /// <summary>Formatted operation-failure blocks, capped when recorded. Empty when the run had none.</summary>
    public IReadOnlyList<string> FailureDetails { get; set; } = [];
    /// <summary>Human-readable pipeline duration (report created ? submitted).</summary>
    public string? Duration { get; set; }
    public string? FacilityId { get; set; }
    /// <summary>
    /// True when this run created <see cref="FacilityId"/>. Leftover cleanup deletes a
    /// facility id other than the run id only when this is set.
    /// </summary>
    public bool AutomationCreatedFacility { get; set; }
    public string? ReportId { get; set; }
    public string? RunConfigurationJson { get; set; }
    public Guid? GeneratedTemplateCacheVersionId { get; set; }
    public int? GeneratedTemplateCacheVersionNumber { get; set; }
    public string? GeneratedTemplateCacheScenarioKey { get; set; }
    public string? GeneratedTemplateSetHash { get; set; }
    /// <summary>TestRail runs that accepted this automation run's results. Empty when nothing was published.</summary>
    public List<TestRailRunReference> TestRailRuns { get; set; } = [];
    /// <summary>
    /// False when this run must not publish to TestRail.
    /// Older rows omit the field and still publish when TestRail is configured.
    /// </summary>
    public bool PublishToTestRail { get; set; } = true;
    public IReadOnlyList<string> Logs { get; set; } = [];
}

/// <summary>One TestRail run that received results for an automation run.</summary>
public sealed class TestRailRunReference
{
    public int RunId { get; set; }
    public string Url { get; set; } = string.Empty;
    /// <summary>Set when the publish response included exactly one test id.</summary>
    public int? TestId { get; set; }
    public string? TestUrl { get; set; }
}
