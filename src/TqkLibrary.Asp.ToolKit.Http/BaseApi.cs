using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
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

        /// <summary>
        /// Settings used to serialize request bodies and deserialize responses; defaults to
        /// <see cref="CreateDefaultJsonSerializerSettings"/>. Null uses <see cref="JsonConvert.DefaultSettings"/>.
        /// </summary>
        internal protected JsonSerializerSettings? DefaultJsonSerializerSettings { get; set; } = CreateDefaultJsonSerializerSettings();

        /// <summary>Relative path of the batch endpoint used by <see cref="Batch()"/>. Default <c>api/$batch</c>.</summary>
        public string BatchPath { get; set; } = "api/$batch";

        /// <summary>
        /// camelCase, nulls ignored. Empty strings are still sent (unlike an ignore-empty-string resolver): otherwise a
        /// request resetting a field to empty would silently mean "leave unchanged".
        /// </summary>
        public static JsonSerializerSettings CreateDefaultJsonSerializerSettings() => new()
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
        };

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