namespace LantanaGroup.Link.Report.Models;

/// <summary>
/// The configured retention window and the limits on a requested one.
/// </summary>
/// <param name="Window">
/// The window a run uses when the request names none, as an ISO-8601 duration. Null when the configured value is
/// invalid, in which case no run can start.
/// </param>
/// <param name="MaxMonths">
/// The longest window allowed in months.
/// </param>
/// <param name="MaxDays">
/// The longest window allowed in days.
/// </param>
public sealed record RetentionSettingsModel(string? Window, int MaxMonths, int MaxDays);
