using System.ComponentModel.DataAnnotations;

namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// An administrator's request for a retention run.
/// </summary>
public sealed record RetentionRunRequestModel
{
    /// <summary>
    /// The retention window, as one ISO-8601 years, months, weeks or days value such as <c>P3M</c> or
    /// <c>P90D</c>, at most 36 months or 1095 days. Leave it out to use the configured window.
    /// </summary>
    [StringLength(20)]
    public string? Window { get; init; }
}
