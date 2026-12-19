using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.Batch;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// One item of a <see cref="BatchBuilder"/>. Pick how to read it with <see cref="As{T}"/>,
    /// <see cref="AsResponse{T}"/> or <see cref="AsVoid"/>; results are available after <see cref="BatchBuilder.SendAsync"/>.
    /// </summary>
    public sealed class BatchItemHandle
    {
        readonly JsonSerializer _serializer;
        string? _batchRequestId;

        internal BatchItemHandle(BatchRequestItem request, JsonSerializerSettings? settings)
        {
            Request = request;
            _serializer = JsonSerializer.Create(settings);
        }

        /// <summary>Item id.</summary>
        public string Id => Request.Id;

        /// <summary>The exported request.</summary>
        public BatchRequestItem Request { get; }

        /// <summary>Whether the batch was sent and this handle completed.</summary>
        public bool IsCompleted { get; private set; }

        /// <summary>Raw response item; null before sending or when the server did not answer this item.</summary>
        public BatchResponseItem? Response { get; private set; }

        /// <summary>Reads <c>data</c> of the item's <see cref="ApiResponse{T}"/>.</summary>
        /// <exception cref="NotSupportedException"><typeparamref name="T"/> is a stream or bytes: such results cannot be batched.</exception>
        public BatchResultHandle<T> As<T>()
        {
            ThrowIfNotJsonResult(typeof(T));
            return new BatchResultHandle<T>(this, () =>
            {
                ApiResponse<T> response = ReadResponse<T>();
                if (response.Data is null)
                    throw new ApiException($"Successful batch item '{Id}' but 'data' is missing for {typeof(T).Name}.")
                    {
                        StatusCode = (HttpStatusCode?)Response?.Status,
                        RequestMethod = new HttpMethod(Request.Method),
                        RequestUri = new Uri(Request.Path, UriKind.Relative),
                        RequestId = response.RequestId,
                    };
                return response.Data;
            });
        }

        /// <summary>Reads the whole <see cref="ApiResponse{T}"/> of the item (meta, request id).</summary>
        /// <exception cref="NotSupportedException"><typeparamref name="T"/> is a stream or bytes.</exception>
        public BatchResultHandle<ApiResponse<T>> AsResponse<T>()
        {
            ThrowIfNotJsonResult(typeof(T));
            return new BatchResultHandle<ApiResponse<T>>(this, ReadResponse<T>);
        }

        /// <summary>Only checks the item succeeded.</summary>
        public BatchVoidResultHandle AsVoid() => new(this, () => ReadResponse<object>(allowEmpty: true));

        internal void Complete(BatchResponseItem? response, string batchRequestId)
        {
            Response = response;
            _batchRequestId = batchRequestId;
            IsCompleted = true;
        }

        static void ThrowIfNotJsonResult(Type type)
        {
            if (typeof(Stream).IsAssignableFrom(type) || type == typeof(byte[]))
                throw new NotSupportedException($"Result type {type.Name} is not JSON: stream/file results cannot be batched, call the endpoint directly.");
        }

        ApiResponse<T> ReadResponse<T>() => ReadResponse<T>(allowEmpty: false);

        ApiResponse<T> ReadResponse<T>(bool allowEmpty)
        {
            if (!IsCompleted) throw new InvalidOperationException("The batch has not been sent yet.");
            HttpMethod method = new(Request.Method);
            Uri uri = new(Request.Path, UriKind.Relative);
            if (Response is null)
                throw new ApiException($"Batch response has no item '{Id}'.")
                {
                    Kind = ApiErrorKind.BatchItemMissing,
                    RequestMethod = method,
                    RequestUri = uri,
                    RequestId = _batchRequestId,
                };

            HttpStatusCode status = (HttpStatusCode)Response.Status;
            JToken? body = Response.Body switch
            {
                null => null,
                JToken token => token,
                object other => JToken.FromObject(other, _serializer),
            };
            string? rawBody = body?.ToString(Formatting.None);

            if (Response.Status < 200 || Response.Status > 299)
            {
                ApiErrorResponse? error = null;
                Exception? inner = null;
                try
                {
                    error = body is JObject ? body.ToObject<ApiErrorResponse>(_serializer) : null;
                    if (error?.Error is null) error = null;
                }
                catch (JsonException ex)
                {
                    inner = ex;
                }
                throw new ApiException<ApiErrorResponse>(message: null!, innerException: inner!)
                {
                    StatusCode = status,
                    RequestMethod = method,
                    RequestUri = uri,
                    RawBody = rawBody,
                    ContentType = rawBody is null ? null : "application/json",
                    Body = error,
                    ApiError = error?.Error,
                    RequestId = error?.RequestId is { Length: > 0 } id ? id : _batchRequestId + ":" + Id,
                };
            }

            if (body is null || body.Type == JTokenType.Null)
            {
                if (allowEmpty) return new ApiResponse<T>();
                throw new ApiException($"Successful batch item '{Id}' but the body is empty, cannot read ApiResponse.")
                {
                    StatusCode = status,
                    RequestMethod = method,
                    RequestUri = uri,
                };
            }

            try
            {
                return body.ToObject<ApiResponse<T>>(_serializer)
                    ?? throw new JsonSerializationException("Body deserialized to null.");
            }
            catch (JsonException ex)
            {
                throw new ApiException<string>(message: null!, innerException: ex)
                {
                    Kind = ApiErrorKind.DeserializeFailed,
                    StatusCode = status,
                    RequestMethod = method,
                    RequestUri = uri,
                    RawBody = rawBody,
                    ContentType = "application/json",
                };
            }
        }
    }
}
