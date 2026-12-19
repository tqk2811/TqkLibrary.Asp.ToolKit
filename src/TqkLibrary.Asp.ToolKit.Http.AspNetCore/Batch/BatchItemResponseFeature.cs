using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System.IO.Pipelines;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Response of one batch item. The part head (status line and headers) is written on the first body write,
    /// flush or at completion; then the body goes straight to the batch response.
    /// </summary>
    public sealed class BatchItemResponseFeature : IHttpResponseFeature, IHttpResponseBodyFeature
    {
        readonly BatchResponseWriter _writer;
        readonly string _id;
        readonly BatchItemResponseStream _stream;
        readonly List<(Func<object, Task> Callback, object State)> _onStarting = new();
        readonly List<(Func<object, Task> Callback, object State)> _onCompleted = new();
        PipeWriter? _pipeWriter;

        public BatchItemResponseFeature(BatchResponseWriter writer, string id)
        {
            _writer = writer ?? throw new ArgumentNullException(nameof(writer));
            _id = id ?? throw new ArgumentNullException(nameof(id));
            _stream = new BatchItemResponseStream(this);
        }

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public bool HasStarted { get; private set; }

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

        public async Task StartAsync(CancellationToken cancellationToken = default)
        {
            if (HasStarted) return;
            // Last registered runs first, as in Kestrel.
            for (int i = _onStarting.Count - 1; i >= 0; i--)
                await _onStarting[i].Callback(_onStarting[i].State).ConfigureAwait(false);
            HasStarted = true;
            await _writer.WritePartHeadAsync(_id, StatusCode, ReasonPhrase, Headers, cancellationToken).ConfigureAwait(false);
        }

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
            => SendFileFallback.SendFileAsync(_stream, path, offset, count, cancellationToken);

        /// <summary>Flushes the pipe writer and writes the head if nothing was written.</summary>
        public async Task CompleteAsync()
        {
            if (_pipeWriter is not null) await _pipeWriter.FlushAsync().ConfigureAwait(false);
            await StartAsync().ConfigureAwait(false);
        }

        internal async Task WriteBodyAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            if (data.Length > 0) await _writer.WriteBodyAsync(data, cancellationToken).ConfigureAwait(false);
        }

        internal async Task FlushAsync(CancellationToken cancellationToken)
        {
            await StartAsync(cancellationToken).ConfigureAwait(false);
            await _writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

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
