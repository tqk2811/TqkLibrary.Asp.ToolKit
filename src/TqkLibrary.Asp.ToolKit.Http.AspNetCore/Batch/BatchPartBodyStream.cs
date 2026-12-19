using Microsoft.AspNetCore.Http.Features;
using System.Net;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Forward-only request body of a batch item (the part body), limited by the item's
    /// <see cref="BatchItemMaxRequestBodySizeFeature"/>. Synchronous reads follow the batch request's
    /// <see cref="IHttpBodyControlFeature.AllowSynchronousIO"/>, like a Kestrel request body.
    /// </summary>
    public sealed class BatchPartBodyStream : Stream
    {
        readonly Stream _inner;
        readonly BatchItemMaxRequestBodySizeFeature _sizeLimit;
        readonly IHttpBodyControlFeature? _bodyControl;
        long _read;

        /// <param name="inner">Part body; not disposed by this stream.</param>
        /// <param name="sizeLimit">Item body limit, read on every read.</param>
        /// <param name="bodyControl">Body control of the batch request; null disallows synchronous reads.</param>
        public BatchPartBodyStream(Stream inner, BatchItemMaxRequestBodySizeFeature sizeLimit, IHttpBodyControlFeature? bodyControl)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _sizeLimit = sizeLimit ?? throw new ArgumentNullException(nameof(sizeLimit));
            _bodyControl = bodyControl;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        /// <exception cref="ApiErrorException">413 <c>BATCH_TOO_LARGE</c>: the body is longer than the limit.</exception>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _sizeLimit.MarkReading();
            return Count(await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        /// <exception cref="InvalidOperationException">The batch request does not allow synchronous IO.</exception>
        public override int Read(Span<byte> buffer)
        {
            if (_bodyControl?.AllowSynchronousIO != true)
                throw new InvalidOperationException("Synchronous operations are disallowed. Call ReadAsync or set AllowSynchronousIO to true instead.");
            _sizeLimit.MarkReading();
            return Count(_inner.Read(buffer));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        int Count(int read)
        {
            _read += read;
            if (_sizeLimit.MaxRequestBodySize is long limit && _read > limit)
                throw new ApiErrorException(HttpStatusCode.RequestEntityTooLarge, ApiErrorCodes.BatchTooLarge, $"The batch item body exceeds {limit} bytes.");
            return read;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
