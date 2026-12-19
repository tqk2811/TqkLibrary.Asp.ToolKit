namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Write-only body stream of a batch item, forwarding to <see cref="BatchItemResponseFeature"/>. Synchronous
    /// writes and flushes follow the batch request's <c>AllowSynchronousIO</c>, like a Kestrel response body.
    /// </summary>
    public sealed class BatchItemResponseStream : Stream
    {
        readonly BatchItemResponseFeature _feature;

        internal BatchItemResponseStream(BatchItemResponseFeature feature) => _feature = feature;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => new(_feature.WriteBodyAsync(buffer, cancellationToken));

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _feature.WriteBodyAsync(buffer.AsMemory(offset, count), cancellationToken);

        // Stream requires a synchronous Write; the batch response is only written asynchronously, so an app that
        // opted into AllowSynchronousIO blocks here, as it would on a Kestrel body.
        public override void Write(byte[] buffer, int offset, int count)
        {
            _feature.ThrowIfSynchronousIODisallowed();
            _feature.WriteBodyAsync(buffer.AsMemory(offset, count), CancellationToken.None).GetAwaiter().GetResult();
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => _feature.FlushAsync(cancellationToken);

        public override void Flush()
        {
            _feature.ThrowIfSynchronousIODisallowed();
            _feature.FlushAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
