namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>Read-only stream of <c>size</c> bytes ('x'); can wait on a gate after the first chunk or fail midway.</summary>
    public sealed class GeneratedStream : Stream
    {
        public const int FirstChunk = 16 * 1024;
        readonly long _size;
        readonly DownloadGate? _gate;
        readonly long? _failAfter;
        long _position;

        public GeneratedStream(long size, DownloadGate? gate, long? failAfter)
        {
            _size = size;
            _gate = gate;
            _failAfter = failAfter;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_failAfter is long fail && _position >= fail) throw new InvalidOperationException("Generated failure.");
            if (_gate is not null && _position == FirstChunk) await _gate.WaitAsync(); // times out if the first chunk never reached the client
            long limit = _position < FirstChunk ? FirstChunk : _size;
            int count = (int)Math.Min(buffer.Length, Math.Min(limit, _size) - _position);
            if (count <= 0) return 0;
            buffer.Span.Slice(0, count).Fill((byte)'x');
            _position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
