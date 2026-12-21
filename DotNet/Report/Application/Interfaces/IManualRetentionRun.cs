using LantanaGroup.Link.Report.Domain.Models;
using LantanaGroup.Link.Shared.Application.Models.Retention;

namespace LantanaGroup.Link.Report.Application.Interfaces;

/// <summary>
/// Carries out a retention run an administrator asked for.
/// </summary>
public interface IManualRetentionRun
{
    /// <summary>
    /// Starts a run, or refuses it while another run is still in progress.
    /// </summary>
    /// <param name="window">
    /// The window to use. Null for the configured one.
    /// </param>
    /// <param name="userId">
    /// The administrator's user id.
    /// </param>
    /// <param name="userName">
    /// The administrator's display name.
    /// </param>
    /// <param name="cancellationToken">
    /// The request's token. It stops the run between batches, never inside one.
    /// </param>
    Task<ManualRetentionRunResult> RequestAsync(RetentionWindow? window,
                                                string userId,
                                                string userName,
                                                CancellationToken cancellationToken);
}
