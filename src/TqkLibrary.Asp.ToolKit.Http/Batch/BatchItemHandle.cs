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

        /// <summary>True when the item is a stream item (moved to the end of the batch).</summary>
        public bool IsStreamItem => Part.IsStreamBody || IsStreamDownload;

        internal bool IsStreamDownload { get; private set; }

        internal bool IsStreamFinished { get; private set; }

        internal BatchResult? Result { get; set; }

        /// <summary>Reads <c>data</c> of the item's <see cref="ApiResponse{T}"/>.</summary>
        /// <exception cref="NotSupportedException"><typeparamref name="T"/> is a stream: use <see cref="AsStream"/>.</exception>
        public BatchResultHandle<T> As<T>()
        {
            EnsureJsonResult(typeof(T));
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
        public BatchResultHandle<ApiResponse<T>> AsResponse<T>()
        {
            EnsureJsonResult(typeof(T));
            return new BatchResultHandle<ApiResponse<T>>(this, () => ReadResponse<T>(allowEmpty: false));
        }

        /// <summary>Only checks the item succeeded (an empty 2xx body is fine).</summary>
        public BatchVoidResultHandle AsVoid() => new(this, () => ReadResponse<JsonElement>(allowEmpty: true));

        /// <summary>
        /// Reads the item's response body as a stream (download). Marks the item as a stream item, so it moves to the
        /// end of the batch; must be called before <see cref="BatchBuilder.SendAsync"/>.
        /// </summary>
        /// <exception cref="InvalidOperationException">The batch was already sent.</exception>
        public BatchStreamHandle AsStream()
        {
            if (_builder.IsSent) throw new InvalidOperationException($"AsStream() of batch item '{Id}' must be called before the batch is sent.");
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
                $"Batch item '{Id}' is not read yet (it is in the stream part of the batch): use GetResultAsync.");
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
        /// when it is the current stream item), so later items can be read. Can be called before or after sending.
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
            return stream ?? throw new InvalidOperationException($"The stream of batch item '{Id}' was already opened.");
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
