namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Request body source of a batch item: the bytes buffered from the part, then (for an upload, whose part was
    /// longer than the buffer) the rest of the forward-only part body. <see cref="Ended"/> completes once the part
    /// body was read to its end (or the item stopped reading it), so the batch can read the next part.
    /// </summary>
    internal sealed class BatchItemRequestBody : Stream
    {
        readonly byte[] _prefix;
        readonly int _prefixLength;
        readonly Stream? _rest;
        readonly TaskCompletionSource<bool> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _position;

        /// <param name="prefix">Buffered bytes.</param>
        /// <param name="prefixLength">Used length of <paramref name="prefix"/>.</param>
        /// <param name="rest">Remaining part body; null when the whole part is buffered. Not disposed here.</param>
        public BatchItemRequestBody(byte[] prefix, int prefixLength, Stream? rest)
        {
            _prefix = prefix;
            _prefixLength = prefixLength;
            _rest = rest;
            if (rest is null) _ended.TrySetResult(true);
        }

        /// <summary>True when the item reads the rest of its body from the batch connection.</summary>
        public bool IsUpload => _rest is not null;

        public Task Ended => _ended.Task;

        /// <summary>Called when the item finished: the batch can then drain what it left.</summary>
        public void MarkEnded() => _ended.TrySetResult(true);

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (TakePrefix(buffer.Span) is int taken and > 0) return taken;
            if (_rest is null || buffer.Length == 0) return 0;
            int read = await _rest.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0) _ended.TrySetResult(true);
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(Span<byte> buffer)
        {
            if (TakePrefix(buffer) is int taken and > 0) return taken;
            if (_rest is null || buffer.Length == 0) return 0;
            int read = _rest.Read(buffer);
            if (read == 0) _ended.TrySetResult(true);
            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        int TakePrefix(Span<byte> buffer)
        {
            int count = Math.Min(buffer.Length, _prefixLength - _position);
            if (count <= 0) return 0;
            _prefix.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
