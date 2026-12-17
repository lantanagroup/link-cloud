using System.IO.Compression;

namespace LantanaGroup.Link.Submission.Application.Services;

/// <summary>
/// Writes a submission ZIP to a caller-supplied stream one entry at a time.
/// The previous entry stream is disposed before the next entry is opened, so a
/// census package is not held as a dictionary of every file plus a second copy
/// of the ZIP.
/// </summary>
public static class SubmissionZipWriter
{
    public readonly record struct Entry(string Name, Func<CancellationToken, Task<Stream>> OpenRead);

    public static async Task WriteAsync(
        Stream destination,
        IAsyncEnumerable<Entry> entries,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(entries);

        ZipArchive? zip = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        try
        {
            await foreach (var entry in entries.WithCancellation(cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name))
                    continue;

                if (!seen.Add(entry.Name))
                    throw new InvalidOperationException($"Duplicate submission file name '{entry.Name}'.");

                await using var source = await entry.OpenRead(cancellationToken).ConfigureAwait(false);
                zip ??= await ZipArchive.CreateAsync(
                    destination, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken: cancellationToken).ConfigureAwait(false);
                var zipEntry = zip.CreateEntry(entry.Name, CompressionLevel.Optimal);
                await using var target = await zipEntry.OpenAsync(cancellationToken).ConfigureAwait(false);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }
            // An empty input still produces a valid empty archive.
            zip ??= await ZipArchive.CreateAsync(
                destination, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (zip is not null)
                await zip.DisposeAsync().ConfigureAwait(false);
        }
    }
}
