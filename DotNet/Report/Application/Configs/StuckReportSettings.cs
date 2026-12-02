using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Report.Application.Options;

/// <summary>
/// How long after it should have finished a report is reported as stuck. Read once at startup.
/// See dev-docs/stuck-report-warning.md.
/// </summary>
/// <remarks>
/// An invalid value falls back to the default. The threshold only decides when to warn and deletes nothing,
/// so a mistyped value must not switch the warning off.
/// </remarks>
public sealed class StuckReportSettings
{
    /// <summary>
    /// The configuration key for the threshold, an ISO-8601 duration such as <c>P7D</c>.
    /// </summary>
    public const string ThresholdKey = "Report:StuckReportThreshold";

    /// <summary>
    /// The threshold used when <see cref="ThresholdKey"/> is not set or is invalid: seven days.
    /// </summary>
    public const string DefaultThresholdText = "P7D";

    /// <summary>
    /// The longest threshold allowed.
    /// </summary>
    public static readonly TimeSpan MaxThreshold = TimeSpan.FromDays(365);

    private static readonly TimeSpan DefaultThreshold = TimeSpan.FromDays(7);

    // Weeks alone, or days and a time part in any combination. Years and months are left out because their
    // length varies. [0-9] rather than \d, which matches any Unicode digit; six digits always fit in an int.
    private static readonly Regex Pattern = new(
        @"^P(?:(?<weeks>[0-9]{1,6})W|(?:(?<days>[0-9]{1,6})D)?(?:T(?:(?<hours>[0-9]{1,6})H)?(?:(?<minutes>[0-9]{1,6})M)?(?:(?<seconds>[0-9]{1,6})S)?)?)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private StuckReportSettings(string thresholdText, TimeSpan threshold, IReadOnlyList<string> errors)
    {
        ThresholdText = thresholdText;
        Threshold = threshold;
        Errors = errors;
    }

    /// <summary>
    /// The threshold as configured, or <see cref="DefaultThresholdText"/> when the key is not set.
    /// </summary>
    public string ThresholdText { get; }

    /// <summary>
    /// The threshold in use: the configured value, or seven days when it is missing or invalid.
    /// </summary>
    public TimeSpan Threshold { get; }

    /// <summary>
    /// Why the configured value was rejected, one message per problem. Empty when it is valid.
    /// </summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// Whether the configured value was accepted. When false, <see cref="Threshold"/> is the default.
    /// </summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>
    /// Logs an error when the configured value was rejected, saying that the default is used instead. Logs
    /// nothing for a valid value. Called once, when Report starts.
    /// </summary>
    public void LogIfInvalid(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (IsValid)
        {
            return;
        }

        logger.LogError(
            "The stuck report threshold is invalid, so the default of {DefaultThreshold} is used: {Errors}",
            DefaultThresholdText,
            string.Join(" ", Errors).SanitizeForLog());
    }

    /// <summary>
    /// Reads and validates <see cref="ThresholdKey"/>, using the default when the key is not set.
    /// </summary>
    public static StuckReportSettings FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Qualified so extract_config_keys.py can resolve it.
        var text = configuration.GetSection(StuckReportSettings.ThresholdKey).Value ?? DefaultThresholdText;

        if (TryParseThreshold(text, out var threshold, out var error))
        {
            return new StuckReportSettings(text, threshold, []);
        }

        return new StuckReportSettings(text, DefaultThreshold, [$"{ThresholdKey} {error}"]);
    }

    /// <summary>
    /// Parses <paramref name="text"/> as an ISO-8601 duration of weeks, or of days, hours, minutes and
    /// seconds, greater than zero and no longer than <see cref="MaxThreshold"/>.
    /// </summary>
    /// <param name="text">
    /// The configured value, such as <c>P7D</c>, <c>P2W</c>, <c>PT12H</c> or <c>PT5M</c>.
    /// </param>
    /// <param name="threshold">
    /// The threshold, when the value is valid.
    /// </param>
    /// <param name="error">
    /// Why the value is invalid, when it is.
    /// </param>
    /// <returns>
    /// Whether the value is a valid threshold.
    /// </returns>
    public static bool TryParseThreshold(string? text,
                                         out TimeSpan threshold,
                                         [NotNullWhen(false)] out string? error)
    {
        threshold = TimeSpan.Zero;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = "is empty. Use an ISO-8601 duration such as P7D.";
            return false;
        }

        var trimmed = text.Trim();
        var match = Pattern.Match(trimmed);

        // "P" and "PT" match the pattern with every part missing, and "P1DT" ends in a time part with nothing in it.
        var hasPart = match.Success && match.Groups.Cast<Group>().Skip(1).Any(g => g.Success);
        if (!hasPart || trimmed.EndsWith('T') || trimmed.EndsWith('t'))
        {
            error = $"'{trimmed}' is not an ISO-8601 duration of weeks, or of days, hours, minutes and seconds, " +
                    "such as P7D, P2W, PT12H or PT5M. Years and months are not accepted.";
            return false;
        }

        var parsed = TimeSpan.FromDays(Part(match, "weeks") * 7.0) +
                     TimeSpan.FromDays(Part(match, "days")) +
                     TimeSpan.FromHours(Part(match, "hours")) +
                     TimeSpan.FromMinutes(Part(match, "minutes")) +
                     TimeSpan.FromSeconds(Part(match, "seconds"));

        if (parsed <= TimeSpan.Zero)
        {
            error = $"'{trimmed}' is zero. The threshold must be longer than zero.";
            return false;
        }

        if (parsed > MaxThreshold)
        {
            error = $"'{trimmed}' is longer than the {MaxThreshold.Days} days allowed.";
            return false;
        }

        threshold = parsed;
        error = null;
        return true;
    }

    private static int Part(Match match, string name)
    {
        var group = match.Groups[name];
        return group.Success ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 0;
    }
}
