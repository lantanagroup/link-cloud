using System.Globalization;
using LantanaGroup.Link.Shared.Application.Services.Security;

namespace LantanaGroup.Link.Report.Application.Options;

/// <summary>
/// How Report deletes its own files when it answers a retention request. Read once at startup.
/// See dev-docs/retention-report-participant.md.
/// </summary>
/// <remarks>
/// An invalid value falls back to the default. The settings only decide how fast files are deleted, never
/// which ones, so a mistyped value must not stop Report from answering.
/// </remarks>
public sealed class RetentionParticipantSettings
{
    /// <summary>
    /// The configuration key for how many of a report's files are deleted at once.
    /// </summary>
    public const string BlobDeleteParallelismKey = "Retention:Participant:BlobDeleteParallelism";

    /// <summary>
    /// The value used when <see cref="BlobDeleteParallelismKey"/> is not set or is invalid.
    /// </summary>
    public const int DefaultBlobDeleteParallelism = 16;

    /// <summary>
    /// The largest value allowed.
    /// </summary>
    public const int MaxBlobDeleteParallelism = 128;

    private RetentionParticipantSettings(int blobDeleteParallelism, string? error)
    {
        BlobDeleteParallelism = blobDeleteParallelism;
        Error = error;
    }

    /// <summary>
    /// How many of a report's files are deleted at once.
    /// </summary>
    public int BlobDeleteParallelism { get; }

    /// <summary>
    /// Why the configured value was rejected. Null when it was accepted or is not set.
    /// </summary>
    public string? Error { get; }

    /// <summary>
    /// Reads and validates <see cref="BlobDeleteParallelismKey"/>, using the default when it is not set.
    /// </summary>
    public static RetentionParticipantSettings FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Qualified so extract_config_keys.py can resolve it.
        var text = configuration.GetSection(RetentionParticipantSettings.BlobDeleteParallelismKey).Value;
        if (text is null)
        {
            return new RetentionParticipantSettings(DefaultBlobDeleteParallelism, null);
        }

        if (int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parallelism) &&
            parallelism is >= 1 and <= MaxBlobDeleteParallelism)
        {
            return new RetentionParticipantSettings(parallelism, null);
        }

        return new RetentionParticipantSettings(
            DefaultBlobDeleteParallelism,
            $"{BlobDeleteParallelismKey} '{text}' is not a whole number from 1 to {MaxBlobDeleteParallelism}.");
    }

    /// <summary>
    /// Logs an error when the configured value was rejected, saying that the default is used instead. Called
    /// once, when Report starts.
    /// </summary>
    public void LogIfInvalid(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (Error is not null)
        {
            logger.LogError("{Error} The default of {Default} is used.",
                            Error.SanitizeForLog(),
                            DefaultBlobDeleteParallelism);
        }
    }
}
