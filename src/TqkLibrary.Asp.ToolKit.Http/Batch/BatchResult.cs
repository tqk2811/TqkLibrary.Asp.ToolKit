using TqkLibrary.Asp.ToolKit.Http.Batch.Models;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Response of a sent batch. Owns the <see cref="HttpResponseMessage"/>: dispose it when done.
    /// Parts are read forward-only in wire order (JSON items, then stream items). A stream item must be read to
    /// end or disposed before any later item can be read. If the connection breaks while reading, that item and
    /// every later one fail with the same error.
    /// </summary>
    public sealed class BatchResult : IAsyncDisposable, IDisposable
    {
        readonly HttpResponseMessage _response;
        readonly HttpContent _requestContent;
        readonly Stream _stream;
        readonly MultipartMixedReader _reader;
        readonly List<BatchItemHandle> _order;
        int _next;
        BatchItemHandle? _openStream;
        Exception? _fault;
        bool _disposed;

        internal BatchResult(HttpResponseMessage response, HttpContent requestContent, Stream stream, string boundary, List<BatchItemHandle> order)
        {
            _response = response;
            _requestContent = requestContent;
            _stream = stream;
            _reader = new MultipartMixedReader(stream, boundary);
            _order = order;
            RequestId = response.Headers.TryGetValues("X-Request-Id", out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
        }

        /// <summary>Request id of the batch call (<c>X-Request-Id</c>), null when absent.</summary>
        public string? RequestId { get; }

        /// <summary>Items in wire (execution) order.</summary>
        public IReadOnlyList<BatchItemHandle> Items => _order;

        internal async Task ReadJsonItemsAsync(CancellationToken cancellationToken)
        {
            while (_next < _order.Count && !_order[_next].IsStreamItem && _fault is null)
                await ReadNextAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <exception cref="InvalidOperationException">A stream item before <paramref name="target"/> is still open or was never opened.</exception>
        internal async Task EnsureReadAsync(BatchItemHandle target, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            while (!target.IsCompleted)
            {
                if (_next >= _order.Count) throw new InvalidOperationException($"Batch item '{target.Id}' is not part of this batch response.");
                if (_openStream is not null && !_openStream.IsStreamFinished)
                {
                    // Skipped while current and never opened: discard its body now.
                    if (_openStream.IsSkipped && _openStream.TryTakeUnopenedStream(out Stream? unopened))
                        await unopened.DisposeAsync().ConfigureAwait(false);
                    else
                        throw new InvalidOperationException(
                            $"Batch item '{target.Id}' cannot be read while stream item '{_openStream.Id}' is open: read it to end, dispose it, or call Skip() on it first.");
                    if (_openStream is not null && !_openStream.IsStreamFinished) continue;
                }
                if (_next >= _order.Count) continue;
                BatchItemHandle next = _order[_next];
                if (next.IsStreamDownload && !next.IsSkipped && !ReferenceEquals(next, target))
                    throw new InvalidOperationException(
                        $"Batch item '{target.Id}' comes after stream item '{next.Id}' on the wire: open stream item '{next.Id}' and read it to end, dispose it, or call Skip() on it first.");
                await ReadNextAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        internal void OnStreamFinished(BatchItemHandle handle)
        {
            if (ReferenceEquals(_openStream, handle)) _openStream = null;
        }

        internal void OnStreamFault(Exception exception)
        {
            Fault(exception, _next);
        }

        async Task ReadNextAsync(CancellationToken cancellationToken)
        {
            BatchItemHandle handle = _order[_next];
            try
            {
                MultipartMixedSection? section = await _reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false);
                if (section is null)
                {
                    // The server stopped early: the remaining items have no response.
                    for (int i = _next; i < _order.Count; i++) _order[i].Complete(null, RequestId);
                    _next = _order.Count;
                    return;
                }
                if (!string.Equals(section.ContentId, handle.Id, StringComparison.Ordinal))
                    throw new FormatException($"Batch response part '{section.ContentId}' arrived where item '{handle.Id}' was expected.");
                _next++;

                ApplicationHttpHead head = await ApplicationHttpReader.ReadHeadAsync(section.Body, cancellationToken).ConfigureAwait(false);
                (int status, string? reason) = head.ParseStatusLine();
                IReadOnlyList<KeyValuePair<string, string>> headers = head.Headers
                    .Where(x => !x.Key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)).ToList();
                string? contentType = head.GetHeader("Content-Type");

                if (handle.IsStreamDownload && handle.IsSkipped && status >= 200 && status <= 299)
                {
                    // Skipped before it was reached: discard the body without buffering it.
                    await section.Body.CopyToAsync(Stream.Null, cancellationToken).ConfigureAwait(false);
                    handle.Complete(new BatchResponsePart
                    {
                        Id = handle.Id,
                        StatusCode = status,
                        ReasonPhrase = reason,
                        Headers = headers,
                        ContentType = contentType,
                    }, RequestId);
                    handle.MarkStreamFinished();
                    return;
                }
                if (handle.IsStreamDownload && status >= 200 && status <= 299)
                {
                    _openStream = handle;
                    handle.CompleteStream(new BatchResponsePart
                    {
                        Id = handle.Id,
                        StatusCode = status,
                        ReasonPhrase = reason,
                        Headers = headers,
                        ContentType = contentType,
                    }, new BatchItemStream(this, handle, section.Body), RequestId);
                    return;
                }

                // JSON results and error bodies are small: buffer them.
                using MemoryStream body = new();
                await section.Body.CopyToAsync(body, cancellationToken).ConfigureAwait(false);
                handle.Complete(new BatchResponsePart
                {
                    Id = handle.Id,
                    StatusCode = status,
                    ReasonPhrase = reason,
                    Headers = headers,
                    ContentType = contentType,
                    Body = body.Length == 0 ? null : body.ToArray(),
                }, RequestId);
            }
            catch (Exception ex)
            {
                // The connection state is unknown after any failure (cancellation included): fail this and later items.
                Fault(ex, _order.IndexOf(handle));
                if (ex is OperationCanceledException) throw;
            }
        }

        void Fault(Exception exception, int fromIndex)
        {
            _fault ??= exception is ApiException ? exception : new ApiException($"The batch response broke: {exception.Message}", exception)
            {
                Kind = ApiErrorKind.DeserializeFailed,
                StatusCode = _response.StatusCode,
                RequestMethod = HttpMethod.Post,
                RequestUri = _response.RequestMessage?.RequestUri,
                RequestId = RequestId,
            };
            for (int i = Math.Max(fromIndex, 0); i < _order.Count; i++)
            {
                if (!_order[i].IsCompleted || _order[i].IsStreamDownload && !_order[i].IsStreamFinished)
                    _order[i].Fail(_fault);
            }
            _next = _order.Count;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _stream.Dispose();
            _response.Dispose();
            _requestContent.Dispose();
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            await _stream.DisposeAsync().ConfigureAwait(false);
            _response.Dispose();
            _requestContent.Dispose();
        }
    }
}
