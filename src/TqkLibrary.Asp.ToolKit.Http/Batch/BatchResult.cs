using TqkLibrary.Asp.ToolKit.Http.Batch.Models;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Response of a sent batch. Owns the <see cref="HttpResponseMessage"/>: dispose it when done.
    /// <para>
    /// Response parts are matched to items by <c>Content-ID</c>, not by position: the server answers in its own
    /// order (finished JSON parts first, then stream items). Parts are read forward-only; a JSON (or error) part
    /// passed while seeking another item is buffered, so JSON results can be read in any order. A stream
    /// (download) part is never buffered: while it is in front on the wire, read it to end, dispose it or call
    /// <c>Skip()</c> on it before reading anything that comes after it. Disposing or skipping drains at most
    /// <c>MaxDrainBytes</c> of it; past that the rest of the batch response is dropped and every unread item fails.
    /// </para>
    /// <para>
    /// Not thread-safe: reading results from two threads at once throws <see cref="InvalidOperationException"/>.
    /// If the connection breaks while reading, every item not read yet fails with the same error.
    /// </para>
    /// </summary>
    public sealed class BatchResult : IAsyncDisposable, IDisposable
    {
        readonly HttpResponseMessage _response;
        readonly HttpContent _requestContent;
        readonly Stream _stream;
        readonly MultipartMixedReader _reader;
        readonly List<BatchItemHandle> _order;
        readonly Dictionary<string, BatchItemHandle> _byId;
        readonly SemaphoreSlim _readLock = new(1, 1);
        readonly long _maxBufferedPartSize;
        bool _ended;
        BatchItemHandle? _openStream;
        Exception? _fault;
        bool _disposed;

        internal BatchResult(HttpResponseMessage response, HttpContent requestContent, Stream stream, string boundary,
            List<BatchItemHandle> order, long maxBufferedPartSize, long maxDrainBytes)
        {
            _response = response;
            _requestContent = requestContent;
            _stream = stream;
            _reader = new MultipartMixedReader(stream, boundary);
            _order = order;
            _byId = order.ToDictionary(x => x.Id, StringComparer.Ordinal);
            _maxBufferedPartSize = maxBufferedPartSize;
            MaxDrainBytes = maxDrainBytes;
            RequestId = response.Headers.TryGetValues("X-Request-Id", out IEnumerable<string>? values) ? values.FirstOrDefault() : null;
        }

        /// <summary>Request id of the batch call (<c>X-Request-Id</c>), null when absent.</summary>
        public string? RequestId { get; }

        /// <summary>Items in request wire order (uploads last).</summary>
        public IReadOnlyList<BatchItemHandle> Items => _order;

        internal long MaxDrainBytes { get; }

        internal bool IsDisposed => _disposed;

        /// <summary>Whether an item other than <paramref name="except"/> may still be read from the connection.</summary>
        internal bool HasUnreadItems(BatchItemHandle except)
            => !_ended && _fault is null && _order.Any(x => !ReferenceEquals(x, except) && !x.IsCompleted);

        /// <summary>Reads parts until every JSON item arrived or a download part is in front.</summary>
        internal async Task ReadBufferedItemsAsync(CancellationToken cancellationToken)
        {
            await EnterAsync().ConfigureAwait(false);
            try
            {
                while (!_ended && _fault is null && _order.Any(x => !x.IsCompleted && !x.IsStreamDownload))
                {
                    if (!await TryPassOpenStreamAsync().ConfigureAwait(false)) return;
                    await ReadNextAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _readLock.Release();
            }
        }

        /// <exception cref="InvalidOperationException">A stream item in front of <paramref name="target"/> on the wire is still unread, or another thread is reading.</exception>
        internal async Task EnsureReadAsync(BatchItemHandle target, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (target.IsCompleted) return;
            await EnterAsync().ConfigureAwait(false);
            try
            {
                while (!target.IsCompleted)
                {
                    if (!await TryPassOpenStreamAsync().ConfigureAwait(false))
                        throw new InvalidOperationException(
                            $"Batch item '{target.Id}' has not arrived yet and stream item '{_openStream!.Id}' is in front of it on the wire: read it to end, dispose it, or call Skip() on it first.");
                    await ReadNextAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _readLock.Release();
            }
        }

        Task EnterAsync()
        {
            if (!_readLock.Wait(0))
                throw new InvalidOperationException("The batch result is being read by another call: a BatchResult is not thread-safe, read its items one at a time.");
            return Task.CompletedTask;
        }

        // False when an unread download is in front on the wire. A skipped, never opened one is discarded here.
        async Task<bool> TryPassOpenStreamAsync()
        {
            if (_openStream is null || _openStream.IsStreamFinished) return true;
            if (_openStream.IsSkipped && _openStream.TryTakeUnopenedStream(out Stream? unopened))
            {
                if (unopened is BatchItemStream item) await item.DrainAsync().ConfigureAwait(false);
                else await unopened.DisposeAsync().ConfigureAwait(false);
                return _openStream is null || _openStream.IsStreamFinished;
            }
            return false;
        }

        internal void OnStreamFinished(BatchItemHandle handle)
        {
            if (ReferenceEquals(_openStream, handle)) _openStream = null;
        }

        internal void OnStreamFault(Exception exception) => Fault(exception);

        /// <summary>A disposed or skipped stream had more left than <see cref="MaxDrainBytes"/>: give up the connection.</summary>
        internal void AbandonConnection(BatchItemHandle handle, string what = "was disposed")
        {
            Fault(new ApiException($"Batch stream item '{handle.Id}' {what} with more than {MaxDrainBytes} bytes left; the rest of the batch response was dropped.")
            {
                Kind = ApiErrorKind.DeserializeFailed,
                StatusCode = _response.StatusCode,
                RequestMethod = HttpMethod.Post,
                RequestUri = _response.RequestMessage?.RequestUri,
                RequestId = RequestId,
            });
            _stream.Dispose();
        }

        async Task ReadNextAsync(CancellationToken cancellationToken)
        {
            BatchItemHandle? handle = null;
            try
            {
                // Cancelled here (skipping a body or reading a part head), the reader is unchanged: the batch can still be read (see the catch filter).
                MultipartMixedSection? section = await _reader.ReadNextSectionAsync(cancellationToken).ConfigureAwait(false);
                if (section is null)
                {
                    // The server stopped early: the remaining items have no response.
                    _ended = true;
                    foreach (BatchItemHandle missing in _order.Where(x => !x.IsCompleted)) missing.Complete(null, RequestId);
                    return;
                }
                string? id = section.ContentId;
                if (id is null || !_byId.TryGetValue(id, out handle))
                    throw new FormatException($"Batch response part '{id}' matches no item of the batch.");
                if (handle.IsCompleted)
                {
                    BatchItemHandle duplicate = handle;
                    handle = null;
                    throw new FormatException($"Batch response has two parts for item '{duplicate.Id}'.");
                }

                ApplicationHttpHead head = await ApplicationHttpReader.ReadHeadAsync(section.Body, cancellationToken).ConfigureAwait(false);
                (int status, string? reason) = head.ParseStatusLine();
                IReadOnlyList<KeyValuePair<string, string>> headers = head.Headers
                    .Where(x => !x.Key.StartsWith("Content-", StringComparison.OrdinalIgnoreCase)).ToList();
                string? contentType = head.GetHeader("Content-Type");
                BatchResponsePart headOnly = new()
                {
                    Id = handle.Id,
                    StatusCode = status,
                    ReasonPhrase = reason,
                    Headers = headers,
                    ContentType = contentType,
                };

                if (handle.IsStreamDownload && handle.IsSkipped && status >= 200 && status <= 299)
                {
                    // Skipped before it was reached: discard the body without buffering it, up to MaxDrainBytes.
                    handle.Complete(headOnly, RequestId);
                    long drained = 0;
                    byte[] skip = new byte[8192];
                    int skipped;
                    while (drained <= MaxDrainBytes && (skipped = await section.Body.ReadAsync(skip, cancellationToken).ConfigureAwait(false)) > 0) drained += skipped;
                    handle.MarkStreamFinished();
                    if (drained > MaxDrainBytes) AbandonConnection(handle, "was skipped");
                    return;
                }
                if (handle.IsStreamDownload && status >= 200 && status <= 299)
                {
                    _openStream = handle;
                    handle.CompleteStream(headOnly, new BatchItemStream(this, handle, section.Body), RequestId);
                    return;
                }

                // JSON results and error bodies: buffer them, within the limit.
                using MemoryStream body = new();
                byte[] chunk = new byte[16 * 1024];
                int read;
                bool tooLarge = false;
                while ((read = await section.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (body.Length + read > _maxBufferedPartSize) tooLarge = true;
                    if (!tooLarge) body.Write(chunk, 0, read);
                }
                if (tooLarge)
                {
                    handle.Fail(new ApiException($"Batch item '{handle.Id}' has a response body larger than {_maxBufferedPartSize} bytes; read it with AsStream() or outside a batch.")
                    {
                        Kind = ApiErrorKind.DeserializeFailed,
                        StatusCode = (System.Net.HttpStatusCode)status,
                        RequestMethod = new HttpMethod(handle.Part.Method),
                        RequestUri = new Uri(handle.Part.PathAndQuery, UriKind.Relative),
                        RequestId = RequestId,
                    });
                    return;
                }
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
            catch (Exception ex) when (!(ex is OperationCanceledException && cancellationToken.IsCancellationRequested && handle is null))
            {
                // The connection state is unknown after any other failure (cancellation inside a part included): fail every unread item.
                Fault(ex);
                if (ex is OperationCanceledException) throw;
            }
        }

        void Fault(Exception exception)
        {
            _fault ??= exception is ApiException ? exception : new ApiException($"The batch response broke: {exception.Message}", exception)
            {
                Kind = ApiErrorKind.DeserializeFailed,
                StatusCode = _response.StatusCode,
                RequestMethod = HttpMethod.Post,
                RequestUri = _response.RequestMessage?.RequestUri,
                RequestId = RequestId,
            };
            foreach (BatchItemHandle item in _order)
            {
                if (!item.IsCompleted || item.IsStreamDownload && !item.IsStreamFinished)
                    item.Fail(_fault);
            }
            _ended = true;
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
