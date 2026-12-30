using System.Globalization;
using System.Text.RegularExpressions;

namespace LantanaGroup.Link.Nhsn.App.Bff.Application.Services.Onboarding;

public static class FieldValidationRules
{
    public const int FacilityNameMaxLength = 100;

    public static readonly Regex UnsafeDisplayTextPattern = new("[<>\\p{Cc}\\p{Cf}]", RegexOptions.Compiled);

    public static bool IsSafeDisplayText(string value) => !UnsafeDisplayTextPattern.IsMatch(value);

    public const int MaxConcurrentRequestsMin = 1;
    public const int MaxConcurrentRequestsCap = 8;
    public const int MaxRetriesMin = 0;
    public const int MaxRetriesCap = 10;
    public const int LagDaysMin = 0;
    public const int LagDaysMax = 59;
    public const int LagHoursMin = 0;
    public const int LagHoursMax = 23;
    public const int LagMinutesMin = 0;
    public const int LagMinutesMax = 59;
    public const int CensusFrequencyMinMinutes = 5;
    public const int CensusFrequencyMaxMinutes = 24 * 60;
    public const int SftpPortMin = 1;
    public const int SftpPortMax = 65535;
    public const int MaxSftpCredentialLength = 256;

    // Terminology refuses a code search shorter than this, so the encounter code list is not asked.
    public const int EncounterCodeSearchMinLength = 3;

    // http://hl7.org/fhir/R4/datatypes.html#id
    public static readonly Regex FhirIdPattern = new("^[A-Za-z0-9\\-.]{1,64}$", RegexOptions.Compiled);

    // 24-hour HH:MM.
    public static readonly Regex PullTimePattern = new("^([01]\\d|2[0-3]):[0-5]\\d$", RegexOptions.Compiled);

    // Just an absolute http(s) URL - "https://fhir.com" is a valid value on its own, same as
    // "https://fhir.com/r4". A path is common (the template's own example is
    // "https://FHIR-HOSTNAME/fhir") but not required - a bare origin is still a real, reachable
    // URL, not something to reject as malformed.
    public static bool IsAbsoluteUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // Hostname or IPv4/IPv6 literal, no scheme/path - what an SFTP client connects to, as opposed
    // to fhirBaseUrl which is a full HTTP(S) URL. Deliberately permissive (this isn't RFC 1123
    // validation): it exists to catch someone pasting a full sftp:// URL or a path into the Host
    // cell, not to reject every unusual-but-real hostname.
    public static readonly Regex SftpHostPattern = new("^(?![^:]*:\\d+$)[A-Za-z0-9]([A-Za-z0-9.\\-:]*[A-Za-z0-9])?$", RegexOptions.Compiled);

    public static bool IsValidSftpHost(string value) =>
        value.Trim().Length is > 0 and <= 253 && SftpHostPattern.IsMatch(value.Trim());

    // A username or password: present, not only whitespace, and short enough to bound what is forwarded.
    // Neither is trimmed or otherwise changed, since a password may legitimately start or end with a space.
    public static bool IsValidSftpCredential(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxSftpCredentialLength;

    // The folder on the SFTP server holding the extract files: absolute, so it never depends on
    // where the login lands.
    public static bool IsValidSftpRemoteDirectory(string value) => value.StartsWith('/');

    // Both are assumed already individually valid "HH:mm" (24-hour, zero-padded) by the time this
    // runs - that format sorts correctly as a plain ordinal string, so no TimeSpan parsing needed.
    public static bool IsPullTimeOrderValid(string minPullTime, string maxPullTime) =>
        string.CompareOrdinal(minPullTime, maxPullTime) < 0;

    public static bool IsNonNegativeInteger(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0;

    public static bool IsIntInRange(string value, int min, int max) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && IsIntInRange(parsed, min, max);

    public static bool IsIntInRange(int value, int min, int max) => value >= min && value <= max;

    public static bool IsPullTime(string value) => PullTimePattern.IsMatch(value);

    public static bool IsFhirId(string value) => FhirIdPattern.IsMatch(value);

    public static int LagTotalMinutes(int days, int hours, int minutes) => days * 24 * 60 + hours * 60 + minutes;

    public static int CensusFrequencyTotalMinutes(int hours, int minutes) => hours * 60 + minutes;

    public static bool IsValidCensusFrequency(int hours, int minutes) =>
        IsIntInRange(CensusFrequencyTotalMinutes(hours, minutes), CensusFrequencyMinMinutes, CensusFrequencyMaxMinutes);

    // Caps on free text and row counts in an onboarding task save. They exist to bound what a single
    // auto-save can push into DraftJson and on to Link, not to describe any Link field's own limit.
    public const int MaxTaskTextLength = 256;
    public const int MaxFhirIdLength = 64;
    public const int MaxCustomFhirPathLength = 2048;
    public const int MaxTaskRows = 2000;

    // PT{hours}H{minutes}M - the census acquisition frequency as the UI and Census exchange it.
    public static readonly Regex CensusFrequencyPattern = new("^PT(\\d{1,4})H(\\d{1,4})M$", RegexOptions.Compiled);

    // Null when the value is not in the PT{h}H{m}M shape at all.
    public static int? CensusFrequencyMinutes(string value)
    {
        var match = CensusFrequencyPattern.Match(value.Trim());
        return match.Success
            ? CensusFrequencyTotalMinutes(
                int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture),
                int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture))
            : null;
    }

    // An ISO 8601 duration (XmlConvert's format, e.g. P1DT2H30M), as Query Dispatch stores the lag.
    // Null when it doesn't parse.
    public static TimeSpan? ParseIsoDuration(string value)
    {
        try
        {
            return System.Xml.XmlConvert.ToTimeSpan(value.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static bool IsValidLagDuration(TimeSpan lag) =>
        lag >= TimeSpan.Zero &&
        IsIntInRange(lag.Days, LagDaysMin, LagDaysMax) &&
        lag.Seconds == 0 &&
        lag.Milliseconds == 0;

    // Stricter than IsAbsoluteUrl, and the rule FacilityAdministrationService enforces before it
    // writes Data Acquisition: well-formed (IsWellFormedUriString rejects unescaped characters like
    // '<' or '[' that TryCreate silently re-encodes), http(s), and a host that is localhost, an IP
    // literal, or a DNS name with at least two labels. Data Acquisition's own FHIR List validation
    // enforces the same, so a bad URL is caught where it's typed rather than later in Census.
    public static bool IsValidFhirServerUrl(string? value)
    {
        if (!Uri.IsWellFormedUriString(value, UriKind.Absolute) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var parsedBaseUrl) ||
            (parsedBaseUrl.Scheme != Uri.UriSchemeHttp && parsedBaseUrl.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        var host = parsedBaseUrl.Host;
        return host == "localhost" || Uri.CheckHostName(host) switch
        {
            UriHostNameType.IPv4 or UriHostNameType.IPv6 => true,
            UriHostNameType.Dns => HasRealDomain(host),
            _ => false
        };
    }

    private static bool HasRealDomain(string host)
    {
        var normalized = host.EndsWith('.') ? host[..^1] : host;
        var labels = normalized.Split('.');
        return labels.Length >= 2 && labels.All(label => label.Length > 0);
    }
}
