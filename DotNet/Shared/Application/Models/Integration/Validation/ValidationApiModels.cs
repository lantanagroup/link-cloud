namespace LantanaGroup.Link.Shared.Application.Models.Integration.Validation;

public class ValidationArtifactApiModel
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public class ValidationCategoryApiModel
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Severity { get; set; }
    public bool Acceptable { get; set; }
    public string? Guidance { get; set; }

    /// <summary>Whether issues in this category may be submitted. The service defaults this to true.</summary>
    public bool Submit { get; set; } = true;

    /// <summary>Whether issues in this category need review. The service defaults this to true.</summary>
    public bool Review { get; set; } = true;
}

/// <summary>
/// Response envelope returned by the Validation service rubric registry API.
/// </summary>
public class VaasApiResponse<T> where T : class
{
    public int? Status { get; set; }
    public string? Message { get; set; }
    public DateTimeOffset? Timestamp { get; set; }
    public T? Data { get; set; }
    public List<string>? Errors { get; set; }
}

/// <summary>
/// Pipeline configuration relevant to VaaS execution.
/// </summary>
public class RubricSettingsApiModel
{
    public bool? DryRunRequiredForPublish { get; set; }
    public string? PipelineRubricId { get; set; }
    public bool? PipelineEnabled { get; set; }
    public bool? PipelineShadowEnabled { get; set; }
}

/// <summary>
/// Rubric registry details, including available versions.
/// </summary>
public class RubricDetailApiModel
{
    public string? RubricId { get; set; }
    public string? Title { get; set; }
    public string? Owner { get; set; }
    public string? LatestPublishedSemver { get; set; }
    public List<RubricVersionSummaryApiModel>? Versions { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>
/// Version metadata used to identify the published pipeline rubric.
/// </summary>
public class RubricVersionSummaryApiModel
{
    public long? RubricVersionId { get; set; }
    public string? RubricId { get; set; }
    public string? Semver { get; set; }
    public string? Status { get; set; }
    public string? Checksum { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? RetiredAt { get; set; }
    public int? CheckCount { get; set; }
}

/// <summary>
/// Zero-based pagination returned by the Validation service rubric result API.
/// </summary>
public class VaasPagedData<T> where T : class
{
    public List<T>? Content { get; set; }
    public int? Page { get; set; }
    public int? Size { get; set; }
    public long? TotalElements { get; set; }
    public int? TotalPages { get; set; }
}

/// <summary>
/// Persisted rubric execution evidence for a report or patient.
/// </summary>
public class RubricResultSummaryApiModel
{
    public Guid? RequestId { get; set; }
    public long? ResultId { get; set; }
    public string? RubricId { get; set; }
    public long? RubricVersionId { get; set; }
    public string? CorrelationId { get; set; }
    public RubricSubjectApiModel? Subject { get; set; }
    public string? Status { get; set; }
    public RubricFindingSummaryApiModel? Summary { get; set; }
    public RubricTraceApiModel? Trace { get; set; }
    public bool? HasExecutionErrors { get; set; }
}

public class RubricSubjectApiModel
{
    public string? FacilityId { get; set; }
    public string? PatientId { get; set; }
    public string? ReportId { get; set; }
    public string? Workflow { get; set; }
    public string? Stage { get; set; }
}

public class RubricFindingSummaryApiModel
{
    public int? ErrorCount { get; set; }
    public int? WarningCount { get; set; }
    public int? InformationCount { get; set; }
}

public class RubricTraceApiModel
{
    public DateTimeOffset? RequestedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public long? DurationMs { get; set; }
    public Dictionary<string, double>? CheckDurationsMs { get; set; }
    public double? CheckWorkMs { get; set; }
    public string? ValidatorVersion { get; set; }
}