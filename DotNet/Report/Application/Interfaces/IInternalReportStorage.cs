using LantanaGroup.Link.Report.Domain;
using LantanaGroup.Link.Report.Models;

namespace LantanaGroup.Link.Report.Application.Interfaces;

/// <summary>
/// Deletes a report's files from internal storage, the only storage a retention cleanup may touch.
/// </summary>
public interface IInternalReportStorage
{
    /// <summary>
    /// The prefix every one of the report's files starts with, ending in a slash so that it cannot match
    /// another report's folder.
    /// </summary>
    /// <exception cref="ReportScrubException">
    /// The report's recorded location is not a folder of its own in the internal container.
    /// </exception>
    string ResolveReportPrefix(ReportScheduleModel reportSchedule);

    /// <summary>
    /// Permanently deletes every file under <paramref name="prefix"/>, up to
    /// <paramref name="maxParallelism"/> at once, and then the folder itself where storage has
    /// real directories. A file that is already gone is not an error.
    /// </summary>
    /// <returns>The number of files deleted by this call. Directories are not counted.</returns>
    /// <exception cref="ReportScrubException">
    /// Listing or deleting failed. It carries the number deleted before the failure.
    /// </exception>
    Task<long> DeleteByPrefixAsync(string prefix, int maxParallelism, CancellationToken cancellationToken);
}
