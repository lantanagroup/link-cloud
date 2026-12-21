namespace LantanaGroup.Link.Report.Application.Interfaces;

/// <summary>
/// Lets one manual retention run at a time start, across every Report instance.
/// </summary>
public interface IRetentionRunLock
{
    /// <summary>
    /// Waits a few seconds for the lock. Dispose the result to release it.
    /// </summary>
    /// <returns>
    /// The held lock, or null when another request kept it for the whole wait.
    /// </returns>
    Task<IAsyncDisposable?> TryAcquireAsync(CancellationToken cancellationToken);
}
