namespace Automation.UI.Services;

/// <summary>
/// Chooses whether success cleanup and run-scope release run on the executor
/// or when the last live provisioning call exits. Closing the scope on a
/// timed-out success drain keeps the executor's finally from releasing twice.
/// </summary>
internal sealed class LiveProvisioningScope
{
    private int _closed;

    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    public async Task AfterSuccessDrainAsync(
        LiveProvisioningDrainResult drain,
        Func<Task> inlineCleanup,
        Func<Task> deferredCleanupAndRelease,
        Func<Func<Task>, Task> defer,
        Action noteDeferred)
    {
        ArgumentNullException.ThrowIfNull(inlineCleanup);
        ArgumentNullException.ThrowIfNull(deferredCleanupAndRelease);
        ArgumentNullException.ThrowIfNull(defer);
        ArgumentNullException.ThrowIfNull(noteDeferred);

        if (drain != LiveProvisioningDrainResult.TimedOut)
        {
            await inlineCleanup();
            return;
        }

        // Closed before the handoff so work that runs immediately, because the
        // call exited in the gap, cannot overlap the finally's own release.
        Interlocked.Exchange(ref _closed, 1);
        try
        {
            noteDeferred();
        }
        finally
        {
            await defer(deferredCleanupAndRelease);
        }
    }

    public async Task FinishAsync(
        Func<Task<LiveProvisioningDrainResult>> drain,
        Func<Task> inlineRelease,
        Func<Task> deferredRelease,
        Func<Func<Task>, Task> defer,
        Action noteDeferred)
    {
        ArgumentNullException.ThrowIfNull(drain);
        ArgumentNullException.ThrowIfNull(inlineRelease);
        ArgumentNullException.ThrowIfNull(deferredRelease);
        ArgumentNullException.ThrowIfNull(defer);
        ArgumentNullException.ThrowIfNull(noteDeferred);

        // Success already handed the scope to the in-flight call.
        if (IsClosed)
            return;

        // Drain again so a cancel that arrived after the success drain still
        // cancels the call. The wait is the same bound as the first drain.
        var result = await drain();
        if (result == LiveProvisioningDrainResult.TimedOut)
        {
            Interlocked.Exchange(ref _closed, 1);
            try
            {
                noteDeferred();
            }
            finally
            {
                await defer(deferredRelease);
            }

            return;
        }

        await inlineRelease();
    }
}
