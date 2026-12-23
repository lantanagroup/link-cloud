namespace LantanaGroup.Link.Shared.Application.Models.Integration.Report;

/// <summary>
/// The configured retention window and the limits on a requested one.
/// </summary>
public class RetentionSettingsApiModel
{
    /// <summary>
    /// The window a run uses when the request names none. Null when the configured value is invalid, in which case
    /// no run can start.
    /// </summary>
    public string? Window { get; set; }

    /// <summary>
    /// The longest window allowed in months.
    /// </summary>
    public int MaxMonths { get; set; }

    /// <summary>
    /// The longest window allowed in days.
    /// </summary>
    public int MaxDays { get; set; }
}
