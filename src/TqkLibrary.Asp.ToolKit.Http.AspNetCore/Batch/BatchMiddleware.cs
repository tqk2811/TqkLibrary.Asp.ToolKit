using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Features.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Options;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Batch endpoint: reads a <c>multipart/mixed</c> request of <c>application/http</c> parts and runs each item,
    /// in received order, through the rest of the pipeline (everything added after <c>UseTqkBatch</c>) with its own
    /// <see cref="HttpContext"/> and DI scope. Each item response is written to the batch response as soon as the
    /// item writes it. See the package README for the pipeline order and hosting notes.
    /// </summary>
    public sealed class BatchMiddleware
    {
        // Connection level features shared by every item; everything else is per item.
        static readonly Type[] SharedFeatures =
        {
            typeof(IHttpConnectionFeature), typeof(ITlsConnectionFeature), typeof(ITlsHandshakeFeature),
            typeof(IHttpRequestLifetimeFeature), typeof(IConnectionItemsFeature),
            // The batch request's own instance: an item allowing synchronous IO allows it on the batch body it reads from.
            typeof(IHttpBodyControlFeature),
        };

        /// <summary>
        /// Identity headers: always inherited from the batch request and refused in a part, so every item of a
        /// batch runs as the batch caller (one identity per batch).
        /// </summary>
        static readonly string[] IdentityHeaders = { "Authorization", "Cookie" };

        // Hop-by-hop and transport headers of the batch connection; a part cannot set them for its item.
        static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
        {
            "Host", "Connection", "Transfer-Encoding", "Expect", "Upgrade", "Keep-Alive", "TE", "Trailer",
        };

        readonly RequestDelegate _next;
        readonly IServiceScopeFactory _scopeFactory;
        readonly ILogger<BatchMiddleware> _logger;
        readonly TqkBatchOptions _options;
        readonly HashSet<string> _inheritedHeaders;
        int _orderWarned;

        public BatchMiddleware(RequestDelegate next, IServiceScopeFactory scopeFactory, ILogger<BatchMiddleware> logger, TqkBatchOptions options)
        {
            _next = next ?? throw new ArgumentNullException(nameof(next));
            _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            if (!_options.Path.HasValue) throw new ArgumentException("The batch path must not be empty.", nameof(options));
            if (_options.MaxItems <= 0) throw new ArgumentException("MaxItems must be positive.", nameof(options));
            _inheritedHeaders = new HashSet<string>(_options.InheritedHeaders, StringComparer.OrdinalIgnoreCase);
            _inheritedHeaders.UnionWith(IdentityHeaders);
        }

        public Task InvokeAsync(HttpContext context)
        {
            if (!context.Request.Path.Equals(_options.Path, StringComparison.OrdinalIgnoreCase))
                return _next(context);
            return RunBatchAsync(context);
        }

        async Task RunBatchAsync(HttpContext context)
        {
            TqkApiEnvelopeOptions envelope = context.RequestServices.GetService<IOptions<TqkApiEnvelopeOptions>>()?.Value ?? new TqkApiEnvelopeOptions();
            if (!HttpMethods.IsPost(context.Request.Method))
            {
                await WriteBatchErrorAsync(context, envelope, StatusCodes.Status405MethodNotAllowed, ApiErrorCodes.ValidationFailed, "The batch endpoint accepts POST only.");
                return;
            }
            string boundary;
            try
            {
                boundary = MultipartMixedWriter.GetBoundary(context.Request.ContentType);
            }
            catch (FormatException ex)
            {
                await WriteBatchErrorAsync(context, envelope, StatusCodes.Status415UnsupportedMediaType, ApiErrorCodes.ValidationFailed, ex.Message);
                return;
            }
            bool continueOnError = _options.ContinueOnError;
            string? continueHeader = context.Request.Headers[BatchWireConstants.ContinueOnErrorHeader].FirstOrDefault();
            if (continueHeader is not null && bool.TryParse(continueHeader, out bool parsed)) continueOnError = parsed;

            if (_options.MaxRequestBodySize is long maxBody
                && context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
                sizeFeature.MaxRequestBodySize = maxBody;

            WarnIfPipelineRanBefore(context);
            string batchId = context.GetRequestId();
            CancellationToken aborted = context.RequestAborted;
            MultipartMixedReader reader = new(context.Request.Body, boundary);
            BatchResponseWriter writer = new(context);
            int count = 0;
            bool stop = false;
            while (true)
            {
                MultipartMixedSection? section;
                ApplicationHttpHead? head = null;
                string? headError = null;
                try
                {
                    section = await reader.ReadNextSectionAsync(aborted);
                    if (section is null) break;
                }
                catch (Exception ex) when (ex is FormatException or IOException or BadHttpRequestException)
                {
                    // A broken multipart body cannot be resynchronized.
                    if (!writer.HasStarted && !aborted.IsCancellationRequested)
                    {
                        await WriteBatchErrorAsync(context, envelope, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, "Invalid batch body: " + ex.Message);
                        return;
                    }
                    _logger.LogWarning(ex, "Batch request body broke. RequestId: {RequestId}", batchId);
                    context.Abort();
                    return;
                }
                count++;
                string id = section.ContentId ?? count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string itemRequestId = batchId + ":" + id;

                if (stop)
                {
                    await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status424FailedDependency, ApiErrorCodes.BatchItemSkipped, "Skipped: an earlier batch item failed.", aborted);
                    continue;
                }
                if (count > _options.MaxItems)
                {
                    await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status413PayloadTooLarge, ApiErrorCodes.BatchTooLarge, $"The batch has more than {_options.MaxItems} items.", aborted);
                    stop = !continueOnError;
                    continue;
                }

                (string Method, string PathAndQuery) line = (string.Empty, string.Empty);
                try
                {
                    head = await ApplicationHttpReader.ReadHeadAsync(section.Body, aborted);
                    line = head.ParseRequestLine();
                }
                catch (FormatException ex)
                {
                    headError = ex.Message;
                }

                int status;
                if (headError is not null || head is null)
                    status = await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, "Invalid batch item: " + headError, aborted);
                else
                {
                    int query = line.PathAndQuery.IndexOf('?');
                    string rawPath = query < 0 ? line.PathAndQuery : line.PathAndQuery.Substring(0, query);
                    string? targetError = ValidateTarget(head.StartLine);
                    PathString path = targetError is null ? PathString.FromUriComponent("/" + rawPath) : default;
                    string relative = path.Value?.TrimStart('/') ?? string.Empty;
                    if (targetError is not null)
                        status = await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, targetError, aborted);
                    else if (head.Headers.Any(x => IdentityHeaders.Contains(x.Key, StringComparer.OrdinalIgnoreCase)))
                        status = await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed,
                            "Batch items share the identity of the batch request: remove the Authorization and Cookie headers from the item (send a separate batch per user).", aborted);
                    else if (path.Equals(_options.Path, StringComparison.OrdinalIgnoreCase))
                        status = await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.BatchNestedNotAllowed, "A batch item cannot be a batch.", aborted);
                    else if (_options.AllowedPathPrefixes.Count > 0 && !_options.AllowedPathPrefixes.Any(x => IsUnderPrefix(relative, x)))
                        status = await WriteItemErrorAsync(writer, envelope, id, itemRequestId, StatusCodes.Status403Forbidden, ApiErrorCodes.BatchPathNotAllowed, $"Path '/{relative}' is not allowed in a batch.", aborted);
                    else
                    {
                        string queryString = query < 0 ? string.Empty : line.PathAndQuery.Substring(query);
                        status = await RunItemAsync(context, envelope, writer, section, head, line.Method, path, queryString, line.PathAndQuery, id, itemRequestId);
                    }
                }
                if (aborted.IsCancellationRequested) return; // connection gone or aborted by an item
                if (status >= 400 && !continueOnError) stop = true;
            }
            await writer.CompleteAsync(aborted);
        }

        async Task<int> RunItemAsync(HttpContext outer, TqkApiEnvelopeOptions envelope, BatchResponseWriter writer, MultipartMixedSection section,
            ApplicationHttpHead head, string method, PathString path, string queryString, string pathAndQuery, string id, string itemRequestId)
        {
            FeatureCollection features = new();
            foreach (Type type in SharedFeatures)
            {
                object? feature = outer.Features[type];
                if (feature is not null) features[type] = feature;
            }

            HeaderDictionary headers = new();
            foreach (KeyValuePair<string, StringValues> header in outer.Request.Headers)
            {
                if (_inheritedHeaders.Contains(header.Key)) headers[header.Key] = header.Value;
            }
            HashSet<string> fromPart = new(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> header in head.Headers)
            {
                if (HopByHopHeaders.Contains(header.Key) || header.Key.StartsWith("Proxy-", StringComparison.OrdinalIgnoreCase)) continue;
                // A part header replaces the inherited one; repeated part headers add values.
                headers[header.Key] = fromPart.Add(header.Key) ? new StringValues(header.Value) : StringValues.Concat(headers[header.Key], header.Value);
            }
            headers["Host"] = outer.Request.Headers.Host;

            IHttpBodyControlFeature? bodyControl = outer.Features.Get<IHttpBodyControlFeature>();
            BatchItemMaxRequestBodySizeFeature sizeLimit = new(_options.MaxPartBodySize);
            features.Set<IHttpRequestFeature>(new HttpRequestFeature
            {
                Protocol = outer.Request.Protocol,
                Scheme = outer.Request.Scheme,
                Method = method,
                PathBase = outer.Request.PathBase,
                Path = path,
                QueryString = queryString,
                RawTarget = "/" + pathAndQuery,
                Headers = headers,
                Body = new BatchPartBodyStream(section.Body, sizeLimit, bodyControl),
            });
            features.Set<IHttpMaxRequestBodySizeFeature>(sizeLimit);
            BatchItemResponseFeature response = new(writer, id, bodyControl);
            features.Set<IHttpResponseFeature>(response);
            features.Set<IHttpResponseBodyFeature>(response);
            features.Set<IHttpRequestIdentifierFeature>(new HttpRequestIdentifierFeature { TraceIdentifier = itemRequestId });
            features.Set<IItemsFeature>(new ItemsFeature());
            // Authentication added after UseTqkBatch runs again per item (from the inherited headers) and replaces it.
            features.Set<IHttpAuthenticationFeature>(new HttpAuthenticationFeature { User = outer.User });

            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            features.Set<IServiceProvidersFeature>(new ServiceProvidersFeature { RequestServices = scope.ServiceProvider });

            DefaultHttpContext child = new(features);
            child.Items[HttpContextRequestIdExtensions.RequestIdItemKey] = itemRequestId;
            child.Response.Headers[envelope.RequestIdHeader] = itemRequestId;

            // IHttpContextAccessor is backed by an AsyncLocal holder shared with the outer request: point it at the item
            // while the item runs so code resolving it (in the item scope or not) sees the item context, then restore
            // the batch context. Items run one at a time, so there is no overlap. Limit: work the item leaves running
            // after it returns (fire-and-forget) still reads the holder, which by then points at the batch context.
            IHttpContextAccessor? accessor = outer.RequestServices.GetService<IHttpContextAccessor>();
            HttpContext? previous = accessor?.HttpContext;
            if (accessor is not null) accessor.HttpContext = child;
            try
            {
                await _next(child);
                await response.CompleteAsync();
            }
            catch (Exception ex)
            {
                if (response.HasStarted || outer.RequestAborted.IsCancellationRequested)
                {
                    // A truncated part must not look complete: the client fails this item and every later one.
                    _logger.LogError(ex, "Batch item failed after its response started. RequestId: {RequestId}", itemRequestId);
                    outer.Abort();
                    return StatusCodes.Status500InternalServerError;
                }
                _logger.LogError(ex, "Batch item failed. RequestId: {RequestId}", itemRequestId);
                response.Headers.Clear();
                ApiErrorResponse error = ApiErrorResponse.Create(itemRequestId, ApiError.Create(ApiErrorCodes.InternalError, ViewModels.AspNetCore.Middleware.ApiExceptionWrapperMiddleware.DefaultErrorMessage));
                await writer.WriteJsonPartAsync(id, StatusCodes.Status500InternalServerError, envelope.RequestIdHeader, itemRequestId, envelope.SerializeError(error), outer.RequestAborted);
                return StatusCodes.Status500InternalServerError;
            }
            finally
            {
                if (accessor is not null) accessor.HttpContext = previous;
                Exception? callbackError = await response.FireOnCompletedAsync();
                if (callbackError is not null)
                    _logger.LogError(callbackError, "OnCompleted callback of batch item failed. RequestId: {RequestId}", itemRequestId);
            }
            return response.StatusCode;
        }

        /// <summary>
        /// Logs once when routing or authentication already ran on the batch request: then they ran once for the
        /// whole batch (and the batch endpoint was matched as a route), which usually means UseTqkBatch is placed
        /// after them. Middlewares before UseTqkBatch run once per batch, not per item.
        /// </summary>
        void WarnIfPipelineRanBefore(HttpContext context)
        {
            if (Volatile.Read(ref _orderWarned) != 0) return;
            bool routed = context.GetEndpoint() is not null;
            bool authenticated = context.Features.Get<Microsoft.AspNetCore.Authentication.IAuthenticateResultFeature>() is not null;
            if ((routed || authenticated) && Interlocked.Exchange(ref _orderWarned, 1) == 0)
                _logger.LogWarning(
                    "UseTqkBatch runs after {Middleware}: middlewares before UseTqkBatch run once per batch, not per item. Place UseTqkBatch before UseRouting/UseAuthentication.",
                    routed ? "routing" : "authentication");
        }

        /// <summary>
        /// Null when the request target is a plain origin-form path, otherwise why it is refused: absolute-form or
        /// <c>//</c> targets, backslashes, <c>.</c>/<c>..</c> segments and encoded dots, slashes or backslashes
        /// could escape the allowed path prefixes once the path is normalized.
        /// </summary>
        static string? ValidateTarget(string startLine)
        {
            string target = startLine.Split(' ')[1];
            int query = target.IndexOf('?');
            string rawPath = query < 0 ? target : target.Substring(0, query);
            if (!rawPath.StartsWith('/') || rawPath.StartsWith("//", StringComparison.Ordinal))
                return "Invalid batch item path: the target must be a path starting with a single '/'.";
            if (rawPath.Contains('\\') || rawPath.Contains("%2e", StringComparison.OrdinalIgnoreCase)
                || rawPath.Contains("%2f", StringComparison.OrdinalIgnoreCase) || rawPath.Contains("%5c", StringComparison.OrdinalIgnoreCase))
                return "Invalid batch item path: backslashes and encoded '.', '/' or '\\' are not allowed.";
            foreach (string segment in rawPath.Split('/'))
            {
                if (segment is "." or "..") return "Invalid batch item path: '.' and '..' segments are not allowed.";
            }
            return null;
        }

        /// <summary>Whether <paramref name="relative"/> is the prefix itself or below it, on a segment boundary.</summary>
        static bool IsUnderPrefix(string relative, string prefix)
        {
            string trimmed = prefix.Trim('/');
            if (trimmed.Length == 0) return true;
            return relative.TrimEnd('/').Equals(trimmed, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(trimmed + "/", StringComparison.OrdinalIgnoreCase);
        }

        static async Task<int> WriteItemErrorAsync(BatchResponseWriter writer, TqkApiEnvelopeOptions envelope, string id, string itemRequestId,
            int statusCode, string code, string message, CancellationToken cancellationToken)
        {
            ApiErrorResponse error = ApiErrorResponse.Create(itemRequestId, ApiError.Create(code, message));
            await writer.WriteJsonPartAsync(id, statusCode, envelope.RequestIdHeader, itemRequestId, envelope.SerializeError(error), cancellationToken);
            return statusCode;
        }

        static async Task WriteBatchErrorAsync(HttpContext context, TqkApiEnvelopeOptions envelope, int statusCode, string code, string message)
        {
            ApiErrorResponse error = ApiErrorResponse.Create(context.GetRequestId(), ApiError.Create(code, message));
            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(envelope.SerializeError(error), context.RequestAborted);
        }
    }
}
