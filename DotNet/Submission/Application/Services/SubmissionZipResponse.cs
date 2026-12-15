using System.IO.Pipelines;

namespace LantanaGroup.Link.Submission.Application.Services;

/// <summary>
/// Writes a submission ZIP to the response pipe without buffering the archive on disk.
/// </summary>
public static class SubmissionZipResponse
{
    public static async Task CopyToAsync(
        PipeWriter destination,
        Func<Stream, CancellationToken, Task> writeZip,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(writeZip);

        using var stream = destination.AsStream(leaveOpen: true);
        await writeZip(stream, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
