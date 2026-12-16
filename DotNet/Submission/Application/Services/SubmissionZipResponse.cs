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

        using var stream = new ZipResponseStream(destination);
        await writeZip(stream, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    // ZIP entry disposal can write synchronously. Advance the pipe without
    // waiting for the client, then flush on the next asynchronous write.
    private sealed class ZipResponseStream(PipeWriter writer) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) =>
            writer.AsStream(leaveOpen: true).FlushAsync(cancellationToken);

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            buffer.CopyTo(writer.GetSpan(buffer.Length));
            writer.Advance(buffer.Length);
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            writer.AsStream(leaveOpen: true).WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
