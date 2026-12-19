using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.Json.Serialization;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
namespace TqkLibrary.Asp.ToolKit.Http
{
    /// <summary>
    /// Base class of HTTP API clients: owns the <see cref="HttpClient"/> usage, the JSON settings, the bearer token
    /// and creates <see cref="RequestBuilder"/>s and <see cref="BatchBuilder"/>s.
    /// </summary>
    public abstract class BaseApi : IDisposable
    {
        internal protected ILogger? _logger;

        /// <summary>
        ///
        /// </summary>
        internal protected readonly HttpClient _httpClient;

        JsonSerializerOptions _jsonSerializerOptions = CreateDefaultJsonSerializerOptions();

        /// <summary>
        /// Options used to serialize request bodies and deserialize responses; defaults to
        /// <see cref="CreateDefaultJsonSerializerOptions"/>. Must match the server's serializer.
        /// </summary>
        internal protected JsonSerializerOptions JsonSerializerOptions
        {
            get => _jsonSerializerOptions;
            set => _jsonSerializerOptions = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// HTTP version requested for every call; default 2.0. With <see cref="HttpVersionPolicy"/> =
        /// <see cref="System.Net.Http.HttpVersionPolicy.RequestVersionOrLower"/> the connection falls back to HTTP/1.1
        /// when the server (or a plain <c>http://</c> address without TLS/ALPN) does not offer HTTP/2.
        /// </summary>
        public Version HttpVersion { get; set; } = System.Net.HttpVersion.Version20;

        /// <summary>How <see cref="HttpVersion"/> is negotiated; default <see cref="System.Net.Http.HttpVersionPolicy.RequestVersionOrLower"/>.</summary>
        public HttpVersionPolicy HttpVersionPolicy { get; set; } = HttpVersionPolicy.RequestVersionOrLower;

        /// <summary>
        /// Forces HTTP/2 without TLS (h2c, prior knowledge): <see cref="HttpVersion"/> 2.0 with
        /// <see cref="System.Net.Http.HttpVersionPolicy.RequestVersionExact"/>. For internal <c>http://</c> services whose
        /// Kestrel endpoint speaks HTTP/2 (<c>Http2</c> or <c>Http1AndHttp2</c>); calls fail if the server does not.
        /// Over <c>https://</c> the default (2.0 or lower, negotiated by ALPN) already uses HTTP/2 when offered.
        /// </summary>
        public void UseHttp2Cleartext()
        {
            HttpVersion = System.Net.HttpVersion.Version20;
            HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        }

        /// <summary>Relative path of the batch endpoint used by <see cref="Batch()"/>. Default <c>api/$batch</c>.</summary>
        public string BatchPath { get; set; } = TqkLibrary.Asp.ToolKit.Http.Batch.Wire.BatchWireConstants.DefaultBatchPath;

        /// <summary>
        /// System.Text.Json web defaults (camelCase, case-insensitive read, numbers in strings accepted) with nulls
        /// ignored when writing; matches the default of <c>TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore</c>.
        /// Empty strings are still sent: otherwise a request resetting a field to empty would silently mean
        /// "leave unchanged". Dictionary keys are written as-is.
        /// </summary>
        public static JsonSerializerOptions CreateDefaultJsonSerializerOptions() => new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };

        /// <summary>Deserializes <paramref name="json"/>; an empty or whitespace body gives <c>default</c> instead of throwing.</summary>
        internal T? DeserializeJson<T>(string? json)
            => string.IsNullOrWhiteSpace(json) ? default : JsonSerializer.Deserialize<T>(json, _jsonSerializerOptions);

        /// <summary>
        /// 
        /// </summary>
        /// <param name="httpMessageHandler"></param>
        /// <param name="disposeHandler"></param>
        /// <exception cref="ArgumentNullException"></exception>
        protected BaseApi(HttpMessageHandler httpMessageHandler, bool disposeHandler = false)
        {
            this._httpClient = new HttpClient(httpMessageHandler ?? throw new ArgumentNullException(nameof(httpMessageHandler)), disposeHandler);
        }

        protected BaseApi(HttpClient httpClient)
        {
            this._httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        }

        /// <summary>
        /// 
        /// </summary>
        /// <exception cref="NotImplementedException"></exception>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
                _httpClient.Dispose();
        }


        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        protected virtual RequestBuilder Build() => new RequestBuilder(this);

        /// <summary>
        /// Public entry to <see cref="Build"/>, for code outside the client (request factories, batches) that needs a
        /// <see cref="RequestBuilder"/> bound to this client.
        /// </summary>
        public RequestBuilder CreateRequest() => Build();

        /// <summary>Starts a batch sent to <see cref="BatchPath"/>.</summary>
        public BatchBuilder Batch() => new BatchBuilder(this, BatchPath);

        /// <summary>Starts a batch sent to <paramref name="batchPath"/>.</summary>
        public BatchBuilder Batch(string batchPath) => new BatchBuilder(this, batchPath);

        /// <summary>
        /// Read on every send while a token refresh may write it concurrently, hence <c>volatile</c>.
        /// </summary>
        volatile AuthenticationHeaderValue? _bearer;
        internal AuthenticationHeaderValue? Bearer => _bearer;

        /// <summary>
        /// Sets (or clears with null/empty) the bearer token attached to every following request of this client,
        /// unless the request already has an <c>Authorization</c> header.
        /// <para>
        /// Does NOT write <c>DefaultRequestHeaders</c>: <see cref="System.Net.Http.Headers.HttpHeaders"/> is not
        /// thread-safe and <see cref="HttpClient"/> reads the default headers while sending, so refreshing the
        /// token during parallel calls would race with them. The token is attached per request instead.
        /// </para>
        /// </summary>
        /// <param name="token"></param>
        public virtual void SetBearerToken(string? token)
        {
            _bearer = string.IsNullOrWhiteSpace(token)
                ? null
                : new AuthenticationHeaderValue("Bearer", token);
        }

        protected internal virtual Task OnBeforeRequestAsync(HttpRequestMessage httpRequestMessage)
        {
            return Task.CompletedTask;
        }
        protected internal virtual Task OnAfterRequestAsync(HttpResponseMessage httpResponseMessage)
        {
            return Task.CompletedTask;
        }
    }
}
