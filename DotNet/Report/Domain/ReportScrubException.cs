namespace LantanaGroup.Link.Report.Domain;

/// <summary>
/// Deleting one report's files for a retention request was refused, or failed part way.
/// </summary>
/// <remarks>
/// The message is sent to Report's cleanup record, so it must be a fixed text. Storage errors quote file
/// names, and those contain patient ids: keep them in the inner exception, which only goes to the log.
/// </remarks>
public sealed class ReportScrubException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    public ReportScrubException(string message, long recordsDeleted = 0, Exception? innerException = null)
        : base(message, innerException)
    {
        RecordsDeleted = recordsDeleted;
    }

    /// <summary>
    /// The number of files deleted before the failure.
    /// </summary>
    public long RecordsDeleted { get; }
}
