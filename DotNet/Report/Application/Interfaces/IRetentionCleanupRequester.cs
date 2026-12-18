using LantanaGroup.Link.Report.Domain.Models;

namespace LantanaGroup.Link.Report.Application.Interfaces;

/// <summary>
/// Records and requests the cleanups of one retention run, whatever started it.
/// </summary>
public interface IRetentionCleanupRequester
{
    /// <summary>
    /// Requests a cleanup for every report past the run's cutoff, in batches of at most
    /// <c>Retention:MaxReportsPerCleanup</c>.
    /// </summary>
    /// <param name="run">
    /// The run to carry out.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the run between batches.
    /// </param>
    /// <param name="batchCancellationToken">
    /// Stops the run inside a batch, which can leave a cleanup recorded but never sent. Pass a token that is
    /// only canceled when the work really has to end.
    /// </param>
    Task<RetentionRunOutcome> RequestAsync(RetentionRunRequest run,
                                           CancellationToken cancellationToken,
                                           CancellationToken batchCancellationToken);
}
