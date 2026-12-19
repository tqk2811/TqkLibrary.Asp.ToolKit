using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System.IO.Pipelines;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Response of one batch item. As in Kestrel, the status, reason and headers are read-only once the response
    /// started (first body write, flush, <see cref="StartAsync"/> or completion). No trailers, upgrades or
    /// WebSockets (the features are not offered).
    /// <para>
    /// Created with the public constructor, the part head is written when the response starts and the body goes
    /// straight to the batch response. Inside a batch run (items run concurrently) the response is instead
    /// <b>buffered</b> when its <c>Content-Type</c> is JSON (<c>application/json</c>, <c>application/problem+json</c>,
    /// <c>+json</c>) or it has no body, and <b>held</b> otherwise (a download): the item waits at its first body
    /// write until the batch releases it, then streams its part directly. A buffered body that grows past the
    /// buffer limit is held the same way (what was buffered is written first).
    /// </para>
    /// </summary>
    public sealed class BatchItemResponseFeature : IHttpResponseFeature, IHttpResponseBodyFeature
    {
        enum Mode { NotStarted, Direct, Buffering, Streaming }

        readonly BatchResponseWriter _writer;
        readonly string _id;
        readonly BatchItemResponseStream _stream;
        readonly List<(Func<object, Task> Callback, object State)> _onStarting = new();
        readonly List<(Func<object, Task> Callback, object State)> _onCompleted = new();
        readonly IHttpBodyControlFeature? _bodyControl;
        readonly BatchItemGate? _gate;
        readonly long _maxBuffered;
        MemoryStream? _buffer;
        Mode _mode;
        PipeWriter? _pipeWriter;
        int _statusCode = StatusCodes.Status200OK;
        string? _reasonPhrase;
        IHeaderDictionary _headers = new HeaderDictionary();

        /// <param name="writer">Batch response writer.</param>
        /// <param name="id">Item id.</param>
        /// <param name="bodyControl">Body control of the item; null disallows synchronous writes.</param>
        public BatchItemResponseFeature(BatchResponseWriter writer, string id, IHttpBodyControlFeature? bodyControl = null)
        {
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _id = id ?? throw new ArgumentNullException(nameof(id));
            _bodyControl = bodyControl;
            _stream = new BatchItemResponseStream(this);
        }

        internal BatchItemResponseFeature(BatchResponseWriter writer, string id, IHttpBodyControlFeature? bodyControl, BatchItemGate gate, long maxBuffered)
            : this(writer, id, bodyControl)
        {
            _gate = gate;
            _maxBuffered = maxBuffered;
        }

        /// <exception cref="InvalidOperationException">Set after the response started.</exception>
        public int StatusCode
        {
            get => _statusCode;
            set { ThrowIfStarted(); _statusCode = value; }
        }

        /// <exception cref="InvalidOperationException">Set after the response started.</exception>
        public string? ReasonPhrase
        {
            get => _reasonPhrase;
            set { ThrowIfStarted(); _reasonPhrase = value; }
        }

        /// <summary>Item response headers; read-only (modifying throws) once the response started.</summary>
        public IHeaderDictionary Headers
        {
            get => _headers;
            set { ThrowIfStarted(); _headers = value ?? throw new ArgumentNullException(nameof(value)); }
        }

        public bool HasStarted => _mode != Mode.NotStarted;

        /// <summary>True once bytes of this part were written to the batch response (it can no longer be replaced by an error part).</summary>
        internal bool IsOnWire => _mode is Mode.Direct or Mode.Streaming;

        void ThrowIfStarted()
        {
            if (HasStarted) throw new InvalidOperationException("The batch item response has already started.");
        }

        internal void ThrowIfSynchronousIODisallowed()
        {
            if (_bodyControl?.AllowSynchronousIO != true)
                throw new InvalidOperationException("Synchronous operations are disallowed. Call WriteAsync or set AllowSynchronousIO to true instead.");
        }

        Stream IHttpResponseFeature.Body
        {
            get => _stream;
            set => throw new NotSupportedException("Replace the batch item body through IHttpResponseBodyFeature.");
        }

        public Stream Stream => _stream;

        public PipeWriter Writer => _pipeWriter ??= PipeWriter.Create(_stream, new StreamPipeWriterOptions(leaveOpen: true));

        public void DisableBuffering() { }

        public void OnStarting(Func<object, Task> callback, object state)
        {
            if (HasStarted) throw new InvalidOperationException("The batch item response has already started.");
            _onStarting.Add((callback, state));
        }

        public void OnCompleted(Func<object, Task> callback, object state) => _onCompleted.Add((callback, state));

        public Task StartAsync(CancellationToken cancellationToken = default) => StartCoreAsync(bodyPending: true, cancellationToken);

        async Task StartCoreAsync(bool bodyPending, CancellationToken cancellationToken)
        {
            if (HasStarted) return;
            // Last registered runs first, as in Kestrel.
            for (int i = _onStarting.Count - 1; i >= 0; i--)
                await _onStarting[i].Callback(_onStarting[i].State).ConfigureAwait(false);
            if (_headers is HeaderDictionary dictionary) dictionary.IsReadOnly = true;
            if (_gate is null)
            {
                _mode = Mode.Direct;
                await _writer.WritePartHeadAsync(_id, StatusCode, ReasonPhrase, Headers, cancellationToken).ConfigureAwait(false);
                return;
            }
            _mode = Mode.Buffering;
            _buffer = new MemoryStream();
            if (bodyPending && !IsJson(_headers.ContentType)) await HoldAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Whether the content type is buffered in a batch (JSON); anything else is a stream item.</summary>
        internal static bool IsJson(string? contentType)
        {
            if (string.IsNullOrEmpty(contentType)) return false;
            string media = contentType.Split(';')[0].Trim();
            return media.Equals("application/json", StringComparison.OrdinalIgnoreCase)
                || media.Equals("application/problem+json", StringComparison.OrdinalIgnoreCase)
                || media.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
        }

        // Waits for the batch to release this item, then writes the head and what was buffered.
        async Task HoldAsync(CancellationToken cancellationToken)
        {
            await _gate!.WaitAsync(_statusCode, cancellationToken).ConfigureAwait(false);
            _mode = Mode.Streaming;
            await _writer.WritePartHeadAsync(_id, StatusCode, ReasonPhrase, Headers, cancellationToken).ConfigureAwait(false);
            if (_buffer is { Length: > 0 })
                await _writer.WriteBodyAsync(_buffer.GetBuffer().AsMemory(0, (int)_buffer.Length), cancellationToken).ConfigureAwait(false);
            _buffer = null;
        }

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
            => SendFileFallback.SendFileAsync(_stream, path, offset, count, cancellationToken);

        /// <summary>Flushes and completes the pipe writer and starts the response if nothing was written.</summary>
        public async Task CompleteAsync()
        {
            if (_pipeWriter is not null)
            {
                await _pipeWriter.FlushAsync().ConfigureAwait(false);
                await _pipeWriter.CompleteAsync().ConfigureAwait(false);
            }
            await StartCoreAsync(bodyPending: false, CancellationToken.None).ConfigureAwait(false);
        }

        internal async Task WriteBodyAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            if (data.Length == 0) return;
            if (_mode == Mode.Buffering)
            {
                if (_buffer!.Length + data.Length <= _maxBuffered)
                {
                    _buffer.Write(data.Span);
                    return;
                }
                await HoldAsync(cancellationToken).ConfigureAwait(false);
            }
            await _writer.WriteBodyAsync(data, cancellationToken).ConfigureAwait(false);
        }

        internal async Task FlushAsync(CancellationToken cancellationToken)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            if (_mode == Mode.Buffering) return;
            await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>The buffered part of a completed item that never reached the wire.</summary>
        internal BatchBufferedPart TakeBufferedPart()
            => new()
            {
                StatusCode = StatusCode,
                ReasonPhrase = ReasonPhrase,
                Headers = Headers,
                Body = _buffer is null ? ReadOnlyMemory<byte>.Empty : _buffer.GetBuffer().AsMemory(0, (int)_buffer.Length),
            };

        /// <summary>Runs the OnCompleted callbacks (last registered first); their errors are returned, not thrown.</summary>
        internal async Task<Exception?> FireOnCompletedAsync()
        {
            Exception? error = null;
            for (int i = _onCompleted.Count - 1; i >= 0; i--)
            {
                try { await _onCompleted[i].Callback(_onCompleted[i].State).ConfigureAwait(false); }
                catch (Exception ex) { error ??= ex; }
            }
            return error;
        }
    }
}
