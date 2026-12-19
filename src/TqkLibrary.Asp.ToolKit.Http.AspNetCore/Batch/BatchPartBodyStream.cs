using System.Net;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>Forward-only request body of a batch item (the part body), with an optional size limit.</summary>
    public sealed class BatchPartBodyStream : Stream
    {
        readonly Stream _inner;
        readonly long? _limit;
        long _read;

        public BatchPartBodyStream(Stream inner, long? limit)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _limit = limit;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <exception cref="ApiErrorException">413 <c>BATCH_TOO_LARGE</c>: the body is longer than the limit.</exception>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            int read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            _read += read;
            if (_limit is long limit && _read > limit)
                throw new ApiErrorException(HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.BatchTooLarge, $"The batch item body exceeds {limit} bytes.");
            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
