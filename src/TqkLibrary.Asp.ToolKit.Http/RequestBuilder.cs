using Microsoft.Extensions.Logging;
using System.Text.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Streams;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.Http.Batch.Models;

namespace TqkLibrary.Asp.ToolKit.Http
{
    /// <summary>
    /// 
    /// </summary>
    public class RequestBuilder
    {
        readonly BaseApi _baseApi;
        internal RequestBuilder(BaseApi baseApi)
        {
            this._baseApi = baseApi;
            this._httpClient = baseApi._httpClient;
        }
        HttpClient _httpClient { get; }
        HttpContent? _httpContent = null;
        bool _httpContentDispose = true;
        // JSON text of the body when it was set with WithJsonBody, so the request can be exported as a batch item.
        string? _jsonBody = null;

        internal BaseApi BaseApi => _baseApi;

        /// <summary>Header value set with <c>WithHeader</c>, null when absent.</summary>
        internal string? GetHeader(string name) => _headers.TryGetValue(name, out string? value) ? value : null;

        Dictionary<string, string> _headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HttpMethod? _method = null;
        Uri? _uri = null;
        Uri? _resolvedUri = null;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(UrlBuilder uri, HttpMethod method)
        {
            return WithUrl((Uri)uri, method);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(UrlBuilder uri)
        {
            return WithUrl((Uri)uri, HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(string uri)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(Uri uri)
        {
            return WithUrl(uri, HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(string uri, HttpMethod method)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), method);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(Uri uri, HttpMethod method)
        {
            this._uri = uri ?? throw new ArgumentNullException(nameof(uri));
            this._method = method ?? throw new ArgumentNullException(nameof(method));
            return this;
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(string uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(Uri uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl(uri, HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(UrlBuilder uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl((Uri)uri, HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(string uri, object obj)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Post).WithJsonBody(obj);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(Uri uri, object obj)
        {
            return WithUrl(uri, HttpMethod.Post).WithJsonBody(obj);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(UrlBuilder uri, object obj)
        {
            return WithUrl((Uri)uri, HttpMethod.Post).WithJsonBody(obj);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithBody(HttpContent httpContent, bool dispose = true)
        {
            this._httpContent = httpContent ?? throw new ArgumentNullException(nameof(httpContent));
            this._httpContentDispose = dispose;
            this._jsonBody = null;
            return this;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithJsonBody(object obj)
        {
            return WithJsonBody(obj, Encoding.UTF8);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="encoding"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithJsonBody(object obj, Encoding encoding)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            string json = JsonSerializer.Serialize(obj, obj.GetType(), _baseApi.JsonSerializerOptions);
            this._baseApi._logger?.LogTrace($"{nameof(WithJsonBody)}: {{json}}",json);
            this._httpContent = new StringContent(json, encoding, "application/json");
            this._httpContentDispose = true;
            this._jsonBody = json;
            return this;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public RequestBuilder WithHeader(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (value is null) throw new ArgumentNullException(nameof(value));
            _headers[key] = value;
            return this;
        }
        public RequestBuilder ParseHeadersFromChrome(string headers)
        {
            if (string.IsNullOrEmpty(headers)) throw new ArgumentNullException(nameof(headers));
            /*
sec-ch-ua:
"Chromium";v="130", "Google Chrome";v="130", "Not?A_Brand";v="99"
sec-ch-ua-arch:
"x86"
sec-ch-ua-bitness:
"64"
sec-ch-ua-form-factors:
"Desktop"
             */
            using StringReader stringReader = new StringReader(headers);
            while (true)
            {
                string? header = stringReader.ReadLine()?.TrimEnd(':');
                if (string.IsNullOrWhiteSpace(header))
                    break;

                string? data = stringReader.ReadLine();
                if (string.IsNullOrWhiteSpace(data))
                    throw new InvalidOperationException($"invalid data format");

                _headers[header!] = data!;
            }
            return this;
        }

        /// <summary>
        /// Exports this request as a <see cref="BatchRequestPart"/> without sending it: method, path relative to
        /// <see cref="HttpClient.BaseAddress"/> (query included), headers and the body. A streamed body (any content that is not
        /// a buffered <see cref="ByteArrayContent"/>: <see cref="StreamContent"/>, multipart...) makes it a stream item
        /// (<see cref="BatchRequestPart.IsStreamBody"/>), which a batch moves to its end.
        /// The client bearer token and the <c>Authorization</c>/<c>Cookie</c> headers are not copied: every item of a
        /// batch shares the identity of the batch request itself.
        /// </summary>
        /// <exception cref="InvalidOperationException">No url/method, or an absolute url outside <see cref="HttpClient.BaseAddress"/>.</exception>
        public BatchRequestPart ToBatchPart(string id)
        {
            if (string.IsNullOrEmpty(id)) throw new ArgumentNullException(nameof(id));
            if (_method == null || _uri == null) throw new InvalidOperationException("Method or uri is null.");

            string path;
            if (_uri.IsAbsoluteUri)
            {
                Uri? baseAddress = _httpClient.BaseAddress;
                if (baseAddress is null || !baseAddress.IsBaseOf(_uri))
                    throw new InvalidOperationException($"Absolute uri '{_uri}' is outside the client BaseAddress and cannot be batched.");
                path = baseAddress.MakeRelativeUri(_uri).OriginalString;
            }
            else
            {
                path = _uri.OriginalString.TrimStart('/');
            }

            return new BatchRequestPart
            {
                Id = id,
                Method = _method.Method,
                PathAndQuery = path,
                Headers = _headers.Where(x => !Batch.BatchBuilder.IsIdentityHeader(x.Key)).ToList(),
                Content = _jsonBody is not null
                    ? new StringContent(_jsonBody, Encoding.UTF8, "application/json")
                    : _httpContent,
                DisposeContent = _jsonBody is not null || _httpContentDispose,
                // Buffered bodies (form-urlencoded, string, bytes) keep their position like JSON; only real streams move to the end.
                IsStreamBody = _jsonBody is null && _httpContent is not null && _httpContent is not ByteArrayContent,
            };
        }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException"></exception>
        public Task<HttpResponseMessage> ExecuteAsync(CancellationToken cancellationToken = default)
            => ExecuteAsync(_completionOption, cancellationToken);

        async Task<HttpResponseMessage> ExecuteAsync(HttpCompletionOption completionOption, CancellationToken cancellationToken)
        {
            if (_method == null || _uri == null) throw new InvalidOperationException($"method or uri is null");

            Uri? uri = _uri;
            if (!uri.IsAbsoluteUri)
            {
                if (_httpClient.BaseAddress == null)
                    throw new InvalidOperationException("Relative URI requires HttpClient.BaseAddress.");
                if (!Uri.TryCreate(_httpClient.BaseAddress, _uri, out uri))
                    throw new UriFormatException($"Cannot combine BaseAddress '{_httpClient.BaseAddress}' with relative URI '{_uri}'.");
            }

            // Keep the uri already combined with BaseAddress so ApiException still has the real address
            // when HttpResponseMessage.RequestMessage is null.
            _resolvedUri = uri;

            using HttpRequestMessage httpRequestMessage = new HttpRequestMessage(_method, uri)
            {
                Version = _baseApi.HttpVersion,
                VersionPolicy = _baseApi.HttpVersionPolicy,
            };
            try
            {
                if (_httpContent != null)
                    httpRequestMessage.Content = _httpContent;

                foreach (var header in _headers)
                {
                    this._baseApi._logger?.LogTrace("Header: {key}: {value}", header.Key, header.Value);
                    // Content-Type, Content-Length... belong to the content headers, not the request headers
                    if (!httpRequestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value))
                    {
                        // Content-Type is usually already set by StringContent: replace it instead of adding a second value
                        httpRequestMessage.Content?.Headers.Remove(header.Key);
                        if (httpRequestMessage.Content is null || !httpRequestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value))
                            throw new InvalidOperationException($"Cannot add header '{header.Key}' to the request.");
                    }
                }

                if (httpRequestMessage.Headers.Accept.Count == 0 && _httpClient.DefaultRequestHeaders.Accept.Count == 0)
                    httpRequestMessage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                var bearer = _baseApi.Bearer;
                if (bearer is not null && httpRequestMessage.Headers.Authorization is null)
                    httpRequestMessage.Headers.Authorization = bearer;

                await _baseApi.OnBeforeRequestAsync(httpRequestMessage).ConfigureAwait(false);

                HttpResponseMessage httpResponseMessage = await _httpClient
                    .SendAsync(
                        httpRequestMessage,
                        completionOption,
                        cancellationToken
                        )
                    .ConfigureAwait(false);

                try
                {
                    await _baseApi.OnAfterRequestAsync(httpResponseMessage).ConfigureAwait(false);
                }
                catch
                {
                    httpResponseMessage.Dispose();
                    throw;
                }

                return httpResponseMessage;
            }
            finally
            {
                // Disposing HttpRequestMessage also disposes its Content: detach it when the caller keeps ownership
                if (!_httpContentDispose) httpRequestMessage.Content = null;
            }
        }
        bool _isCheckStatusCode = true;
        public RequestBuilder WithCheckStatusCode(bool isCheck)
        {
            _isCheckStatusCode = isCheck;
            return this;
        }

        bool _isSuccessBodySensitive;
        /// <summary>
        /// Marks the body of a 2xx response of this call as secret (e.g. an endpoint that returns a freshly
        /// issued token). If that body then fails to deserialize into TResult, the thrown <see cref="ApiException"/>
        /// has <see cref="ApiException.IsBodySensitive"/> set: its Message, ToString, Data and debugger display
        /// omit the body, and the JSON inner exception is replaced by a summary that keeps no value.
        /// Error bodies (non 2xx) are still printed, they are needed for diagnosis.
        /// </summary>
        /// <returns></returns>
        public RequestBuilder WithSensitiveSuccessBody()
        {
            _isSuccessBodySensitive = true;
            return this;
        }

        // Buffer the whole body inside SendAsync by default so HttpClient.Timeout also covers the download.
        // This used to be hardcoded to ResponseHeadersRead: SendAsync returned as soon as the headers arrived
        // and no timeout protected the body read afterwards -> a half-open connection (a proxy or the network
        // dying midway) made a tokenless ReadAsStringAsync() hang forever.
        // Streaming (large downloads, partial reads) is opt-in through WithCompletionOption.
        HttpCompletionOption _completionOption = HttpCompletionOption.ResponseContentRead;
        public RequestBuilder WithCompletionOption(HttpCompletionOption completionOption)
        {
            _completionOption = completionOption;
            return this;
        }


        static readonly Type typeString = typeof(string);
        static readonly Type typeBuffer = typeof(byte[]);
        static readonly Type typeStream = typeof(Stream);
        /// <summary>
        /// 
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TException"></typeparam>
        /// <returns></returns>
        /// <exception cref="ApiException"></exception>
        public async Task<TResult> ExecuteAsync<TResult, TException>(CancellationToken cancellationToken = default)
            where TResult : class
            where TException : class
        {
            // Handing the stream to the caller requires ResponseHeadersRead: do not buffer it first.
            HttpCompletionOption completionOption = typeof(TResult).Equals(typeStream)
                ? HttpCompletionOption.ResponseHeadersRead
                : _completionOption;

            HttpResponseMessage rep = await ExecuteAsync(completionOption, cancellationToken).ConfigureAwait(false);
            if (!_isCheckStatusCode || rep.IsSuccessStatusCode)
            {
                if (typeof(TResult).Equals(typeBuffer))
                {
                    try
                    {
                        return ((await rep.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)) as TResult)!;
                    }
                    finally
                    {
                        rep.Dispose();
                    }
                }
                if (typeof(TResult).Equals(typeStream))//not dispose rep
                {
                    try
                    {
                        Stream stream = await rep.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                        return (new HttpResponseStreamWrapper(rep, stream) as TResult)!;
                    }
                    catch
                    {
                        rep.Dispose();
                        throw;
                    }
                }
            }


            // Kept so the ApiException can tell "server returned an error" apart from
            // "server returned 2xx but the body did not match TResult".
            Exception? deserializeError = null;
            try
            {
                string? content_res = await rep.Content
                    .ReadAsStringAsync(cancellationToken)
                        .ConfigureAwait(false);

                if (!_isCheckStatusCode || rep.IsSuccessStatusCode)
                {
                    if (typeof(TResult).Equals(typeString))
                    {
                        return (content_res as TResult)!;
                    }
                    else
                    {
                        try
                        {
                            return _baseApi.DeserializeJson<TResult>(content_res)!;
                        }
                        catch (Exception ex)
                        {
                            //jump to error, keeping the reason to attach to the ApiException
                            deserializeError = ex;
                        }
                    }
                }

                throw CreateApiException<TException>(rep, content_res, deserializeError);
            }
            finally
            {
                rep.Dispose();
            }
        }

        /// <summary>
        /// Builds the <see cref="ApiException"/> for a failed call, with every piece of context the response
        /// still holds. Must run before the response is disposed.
        /// </summary>
        internal ApiException CreateApiException<TException>(HttpResponseMessage rep, string? content, Exception? deserializeError)
            where TException : class
        {
            ApiErrorKind kind = deserializeError is null ? ApiErrorKind.HttpStatus : ApiErrorKind.DeserializeFailed;
            bool isBodySensitive = _isSuccessBodySensitive && rep.IsSuccessStatusCode;
            if (isBodySensitive && deserializeError is not null) deserializeError = RedactJsonError(deserializeError);
            Uri? requestUri = rep.RequestMessage?.RequestUri ?? _resolvedUri ?? _uri;
            ApiErrorResponse? apiErrorResponse = isBodySensitive ? null : TryReadApiErrorResponse(content);
            string? requestId = apiErrorResponse?.RequestId is { Length: > 0 } bodyRequestId
                ? bodyRequestId
                : (rep.Headers.TryGetValues("X-Request-Id", out IEnumerable<string>? values) ? values.FirstOrDefault() : null);

            if (typeof(TException).Equals(typeString))
            {
                return new ApiException<string>(rep, content, content, deserializeError)
                {
                    Kind = kind,
                    RequestMethod = _method,
                    RequestUri = requestUri,
                    IsBodySensitive = isBodySensitive,
                    ApiError = apiErrorResponse?.Error,
                    RequestId = requestId,
                };
            }

            TException? body = null;
            Exception? innerException = deserializeError;
            // A secret 2xx body is not an error body: parsing it into TException would only copy the secret
            // into Body.
            if (!isBodySensitive)
            {
                try
                {
                    body = _baseApi.DeserializeJson<TException>(content);
                }
                catch (Exception ex)
                {
                    // An error body that is not JSON (an HTML error page, a proxy notice) must NOT leak a raw
                    // JsonException: callers catching ApiException would miss it and the stack trace would
                    // point at the wrong place. Keep it as InnerException, RawBody still carries the evidence.
                    innerException ??= ex;
                }
            }

            return new ApiException<TException>(rep, content, body, innerException)
            {
                Kind = kind,
                RequestMethod = _method,
                RequestUri = requestUri,
                IsBodySensitive = isBodySensitive,
                ApiError = apiErrorResponse?.Error,
                RequestId = requestId,
            };
        }

        /// <summary>Reads the body as an <see cref="ApiErrorResponse"/> when it looks like one; never throws.</summary>
        ApiErrorResponse? TryReadApiErrorResponse(string? content)
        {
            if (string.IsNullOrWhiteSpace(content) || content.TrimStart()[0] != '{') return null;
            try
            {
                ApiErrorResponse? response = _baseApi.DeserializeJson<ApiErrorResponse>(content);
                return response?.Error is null ? null : response;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// JSON error messages and inner exceptions may quote the offending value, so for a secret body only the
        /// exception type and the position are kept; the original exception, and its own inner chain, are dropped.
        /// </summary>
        static Exception RedactJsonError(Exception error)
        {
            const string omitted = "message omitted: sensitive body";
            if (error is JsonException json)
                return new JsonException(
                    $"{error.GetType().FullName} ({omitted}). Path '{json.Path}', line {json.LineNumber}, position {json.BytePositionInLine}.",
                    json.Path, json.LineNumber, json.BytePositionInLine);
            return new Exception($"{error.GetType().FullName} ({omitted}).");
        }

        /// <summary>
        /// 
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <returns></returns>
        public Task<TResult> ExecuteAsync<TResult>(CancellationToken cancellationToken = default) where TResult : class
        {
            return ExecuteAsync<TResult, string>(cancellationToken);
        }
    }
}
