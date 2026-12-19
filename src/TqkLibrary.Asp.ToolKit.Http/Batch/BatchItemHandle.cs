using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using TqkLibrary.Asp.ToolKit.Http.Batch.Models;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// One item of a <see cref="BatchBuilder"/>. Choose how to read it with <see cref="As{T}"/>,
    /// <see cref="AsResponse{T}"/>, <see cref="AsVoid"/> or <see cref="AsStream"/> (before sending).
    /// </summary>
    public sealed class BatchItemHandle
    {
        readonly BatchBuilder _builder;
        readonly JsonSerializerOptions _jsonOptions;
        string? _batchRequestId;
        Exception? _failure;
        Stream? _stream;
        bool _streamOpened;
        string? _mode;

        internal BatchItemHandle(BatchBuilder builder, BatchRequestPart part, JsonSerializerOptions jsonOptions)
        {
            _builder = builder;
            Part = part;
            _jsonOptions = jsonOptions;
        }

        /// <summary>Item id.</summary>
        public string Id => Part.Id;

        /// <summary>The exported request.</summary>
        public BatchRequestPart Part { get; }

        /// <summary>Whether this item's response part was read (or the item failed).</summary>
        public bool IsCompleted { get; private set; }

        /// <summary>Response status and headers (body buffered for JSON items, null for an open stream item); null when missing.</summary>
        public BatchResponsePart? Response { get; private set; }

        /// <summary>True when the item is a stream item: an upload (moved to the end of the request) or a download.</summary>
        public bool IsStreamItem => Part.IsStreamBody || IsStreamDownload;

        /// <summary>True when the request body is a stream (upload): such items are sent last, in Add order.</summary>
        public bool IsUpload => Part.IsStreamBody;

        /// <summary>The item's own <c>Authorization</c>/<c>Cookie</c> headers at Add, checked again against the batch identity when sending.</summary>
        internal string? ItemAuthorization { get; init; }

        internal string? ItemCookie { get; init; }

        internal bool IsStreamDownload { get; private set; }

        internal bool IsStreamFinished { get; private set; }

        internal BatchResult? Result { get; set; }

        /// <summary>Reads <c>data</c> of the item's <see cref="ApiResponse{T}"/>.</summary>
        /// <exception cref="NotSupportedException"><typeparamref name="T"/> is a stream: use <see cref="AsStream"/>.</exception>
        /// <exception cref="InvalidOperationException">The item is already read another way (<see cref="AsStream"/>).</exception>
        public BatchResultHandle<T> As<T>()
        {
            EnsureJsonResult(typeof(T));
            SetMode("json");
            return new BatchResultHandle<T>(this, () =>
            {
                ApiResponse<T> response = ReadResponse<T>(allowEmpty: false);
                if (response.Data is null)
                    throw new ApiException($"Successful batch item '{Id}' but 'data' is missing for {typeof(T).Name}.")
                    {
                        StatusCode = (HttpStatusCode?)Response?.StatusCode,
                        RequestMethod = new HttpMethod(Part.Method),
                        RequestUri = new Uri(Part.PathAndQuery, UriKind.Relative),
                        RequestId = response.RequestId,
                    };
                return response.Data;
            });
        }

        /// <summary>Reads the whole <see cref="ApiResponse{T}"/> of the item (meta, request id).</summary>
        /// <exception cref="NotSupportedException"><typeparamref name="T"/> is a stream: use <see cref="AsStream"/>.</exception>
        /// <exception cref="InvalidOperationException">The item is already read another way (<see cref="AsStream"/>).</exception>
        public BatchResultHandle<ApiResponse<T>> AsResponse<T>()
        {
            EnsureJsonResult(typeof(T));
            SetMode("json");
            return new BatchResultHandle<ApiResponse<T>>(this, () => ReadResponse<T>(allowEmpty: false));
        }

        /// <summary>Only checks the item succeeded (an empty 2xx body is fine).</summary>
        /// <exception cref="InvalidOperationException">The item is already read another way (<see cref="AsStream"/>).</exception>
        public BatchVoidResultHandle AsVoid()
        {
            SetMode("json");
            return new(this, () => ReadResponse<JsonElement>(allowEmpty: true));
        }

        // JSON readers (As, AsResponse, AsVoid) can be mixed; a stream item cannot also be read as JSON, or back.
        void SetMode(string mode)
        {
            if (_mode is not null && _mode != mode)
                throw new InvalidOperationException(mode == "stream"
                    ? $"Batch item '{Id}' is already read as JSON (As/AsResponse/AsVoid): it cannot also be a stream item."
                    : $"Batch item '{Id}' is a stream item (AsStream): it cannot also be read as JSON.");
            _mode = mode;
        }

        /// <summary>
        /// Reads the item's response body as a stream (download); must be called before
        /// <see cref="BatchBuilder.SendAsync"/>. The item keeps its place in the request; the server sends download
        /// parts after the JSON parts.
        /// </summary>
        /// <exception cref="InvalidOperationException">The batch was already sent, or the item is already read as JSON.</exception>
        public BatchStreamHandle AsStream()
        {
            if (_builder.IsSent) throw new InvalidOperationException($"AsStream() of batch item '{Id}' must be called before the batch is sent.");
            SetMode("stream");
            IsStreamDownload = true;
            return new BatchStreamHandle(this);
        }

        internal async Task EnsureReadAsync(CancellationToken cancellationToken)
        {
            if (IsCompleted) return;
            BatchResult result = Result ?? throw new InvalidOperationException("The batch has not been sent yet.");
            await result.EnsureReadAsync(this, cancellationToken).ConfigureAwait(false);
        }

        internal void EnsureReadSync()
        {
            if (IsCompleted) return;
            if (Result is null) throw new InvalidOperationException("The batch has not been sent yet.");
            throw new InvalidOperationException(
                $"Batch item '{Id}' has not arrived yet (it comes after a stream item on the wire): use GetResultAsync.");
        }

        internal void Complete(BatchResponsePart? response, string? batchRequestId)
        {
            Response = response;
            _batchRequestId = batchRequestId;
            IsCompleted = true;
        }

        internal void CompleteStream(BatchResponsePart response, Stream stream, string? batchRequestId)
        {
            _stream = stream;
            Complete(response, batchRequestId);
        }

        internal void MarkStreamFinished() => IsStreamFinished = true;

        /// <summary>True after <see cref="Skip"/>.</summary>
        public bool IsSkipped { get; private set; }

        /// <summary>
        /// Discards this item: its body is drained without being opened when the reader reaches it (or right away
        /// when it is the current stream item), so later items can be read; at most <c>MaxDrainBytes</c> of a download
        /// is drained, past that the rest of the batch response is dropped and every unread item fails. Can be called
        /// before or after sending.
        /// Reading the result or opening the stream afterwards throws. An already opened stream is discarded by
        /// disposing it instead.
        /// </summary>
        /// <exception cref="InvalidOperationException">The stream of this item was already opened.</exception>
        public void Skip()
        {
            if (_streamOpened) throw new InvalidOperationException($"The stream of batch item '{Id}' is already open: dispose it to discard the rest.");
            IsSkipped = true;
        }

        internal bool TryTakeUnopenedStream([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Stream? stream)
        {
            stream = _streamOpened ? null : _stream;
            _stream = null;
            return stream is not null;
        }

        void ThrowIfSkipped()
        {
            if (IsSkipped) throw new InvalidOperationException($"Batch item '{Id}' was skipped.");
        }

        internal void Fail(Exception exception)
        {
            _failure ??= exception;
            IsCompleted = true;
            IsStreamFinished = true;
        }

        internal Stream TakeStream()
        {
            if (_streamOpened) throw new InvalidOperationException($"The stream of batch item '{Id}' was already opened.");
            ThrowIfSkipped();
            ThrowIfFailedOrMissing();
            if (Response!.StatusCode < 200 || Response.StatusCode > 299 || _stream is null)
            {
                ThrowIfError();
                throw new InvalidOperationException($"Batch item '{Id}' has no stream body.");
            }
            Stream stream = _stream;
            _stream = null;
            _streamOpened = true;
            return stream;
        }

        static void EnsureJsonResult(Type type)
        {
            if (typeof(Stream).IsAssignableFrom(type))
                throw new NotSupportedException($"Result type {type.Name} is a stream: use AsStream().");
        }

        void ThrowIfFailedOrMissing()
        {
            if (_failure is not null) ExceptionDispatchInfo.Capture(_failure).Throw();
            if (Response is null)
                throw new ApiException($"Batch response has no item '{Id}'.")
                {
                    Kind = ApiErrorKind.BatchItemMissing,
                    RequestMethod = new HttpMethod(Part.Method),
                    RequestUri = new Uri(Part.PathAndQuery, UriKind.Relative),
                    RequestId = _batchRequestId,
                };
        }

        void ThrowIfError()
        {
            BatchResponsePart response = Response!;
            if (response.StatusCode >= 200 && response.StatusCode <= 299) return;
            string? text = response.Body is null ? null : Encoding.UTF8.GetString(response.Body);
            ApiErrorResponse? error = null;
            Exception? inner = null;
            if (!string.IsNullOrWhiteSpace(text) && text.TrimStart()[0] == '{')
            {
                try
                {
                    error = JsonSerializer.Deserialize<ApiErrorResponse>(text, _jsonOptions);
                    if (error?.Error is null) error = null;
                }
                catch (JsonException ex)
                {
                    inner = ex;
                }
            }
            throw new ApiException<ApiErrorResponse>(message: null!, innerException: inner!)
            {
                StatusCode = (HttpStatusCode)response.StatusCode,
                ReasonPhrase = response.ReasonPhrase,
                RequestMethod = new HttpMethod(Part.Method),
                RequestUri = new Uri(Part.PathAndQuery, UriKind.Relative),
                RawBody = text,
                ContentType = response.ContentType,
                Body = error,
                ApiError = error?.Error,
                RequestId = error?.RequestId is { Length: > 0 } id ? id : response.GetHeader("X-Request-Id"),
            };
        }

        ApiResponse<T> ReadResponse<T>(bool allowEmpty)
        {
            ThrowIfSkipped();
            ThrowIfFailedOrMissing();
            ThrowIfError();
            BatchResponsePart response = Response!;
            HttpStatusCode status = (HttpStatusCode)response.StatusCode;
            string? text = response.Body is null ? null : Encoding.UTF8.GetString(response.Body);
            string? requestId = response.GetHeader("X-Request-Id");

            if (string.IsNullOrWhiteSpace(text))
            {
                if (allowEmpty) return new ApiResponse<T>();
                throw new ApiException($"Successful batch item '{Id}' but the body is empty, cannot read ApiResponse.")
                {
                    StatusCode = status,
                    RequestMethod = new HttpMethod(Part.Method),
                    RequestUri = new Uri(Part.PathAndQuery, UriKind.Relative),
                    RequestId = requestId,
                };
            }

            try
            {
                if (response.ContentType is not null && !response.ContentType.Contains("json", StringComparison.OrdinalIgnoreCase))
                    throw new JsonException($"Content type '{response.ContentType}' is not JSON.");
                return JsonSerializer.Deserialize<ApiResponse<T>>(text, _jsonOptions)
                    ?? throw new JsonException("Body deserialized to null.");
            }
            catch (JsonException ex)
            {
                throw new ApiException<string>(message: null!, innerException: ex)
                {
                    Kind = ApiErrorKind.DeserializeFailed,
                    StatusCode = status,
                    RequestMethod = new HttpMethod(Part.Method),
                    RequestUri = new Uri(Part.PathAndQuery, UriKind.Relative),
                    RawBody = text,
                    ContentType = response.ContentType,
                    RequestId = requestId,
                };
            }
        }
    }
}
