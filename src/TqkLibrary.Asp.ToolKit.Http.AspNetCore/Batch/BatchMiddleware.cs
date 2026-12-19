using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Features.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch.Models;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Options;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Batch endpoint: reads a <c>multipart/mixed</c> request of <c>application/http</c> parts and runs the items
    /// CONCURRENTLY (up to <see cref="TqkBatchOptions.MaxConcurrency"/>) through the rest of the pipeline
    /// (everything added after <c>UseTqkBatch</c>), each with its own <see cref="HttpContext"/> and DI scope.
    /// Items are independent: the batch gives no order between them. Once every item finished or is held at its
    /// stream gate, the buffered (JSON and error) parts are written, then the held stream items are released one
    /// at a time, in wire order, each streaming its part directly. See the package README for details.
    /// </summary>
    public sealed class BatchMiddleware
    {
        // Connection level features shared by every item; everything else is per item.
        static readonly Type[] SharedFeatures =
        {
            typeof(IHttpConnectionFeature), typeof(ITlsConnectionFeature), typeof(ITlsHandshakeFeature),
            typeof(IConnectionItemsFeature),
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
            if (_options.MaxConcurrency <= 0) throw new ArgumentException("MaxConcurrency must be positive.", nameof(options));
            if (_options.MaxPendingStreams <= 0) throw new ArgumentException("MaxPendingStreams must be positive.", nameof(options));
            if (_options.MaxBufferedRequestSize < 0) throw new ArgumentException("MaxBufferedRequestSize must not be negative.", nameof(options));
            if (_options.MaxBufferedResponseSize < 0) throw new ArgumentException("MaxBufferedResponseSize must not be negative.", nameof(options));
            if (_options.PendingStreamTimeout <= TimeSpan.Zero && _options.PendingStreamTimeout != Timeout.InfiniteTimeSpan)
                throw new ArgumentException("PendingStreamTimeout must be positive or infinite.", nameof(options));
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
            BatchRun run = new(context, envelope, new BatchResponseWriter(context), continueOnError, _options.MaxConcurrency, CreateSnapshot(context));
            try
            {
                await RunPartsAsync(run, boundary);
            }
            finally
            {
                // Whatever happened, no item may stay parked at its gate.
                foreach (BatchItemExecution entry in run.Entries) entry.Gate?.Cancel();
                foreach (BatchItemExecution entry in run.Entries)
                {
                    if (entry.Run is null) continue;
                    try { await entry.Run; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Batch item ended with an error. RequestId: {RequestId}", entry.RequestId); }
                }
                run.Concurrency.Dispose();
            }
        }

        async Task RunPartsAsync(BatchRun run, string boundary)
        {
            HttpContext context = run.Context;
            string batchId = context.GetRequestId();
            CancellationToken aborted = context.RequestAborted;
            MultipartMixedReader reader = new(context.Request.Body, boundary);
            int count = 0;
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
                    if (!run.Writer.HasStarted && !aborted.IsCancellationRequested)
                    {
                        // Let the running items finish before answering with a batch level error.
                        foreach (BatchItemExecution entry in run.Entries) entry.Gate?.Cancel();
                        await Task.WhenAll(run.Entries.Where(x => x.Run is not null).Select(x => x.Run!.ContinueWith(_ => { }, TaskScheduler.Default)));
                        await WriteBatchErrorAsync(context, run.Envelope, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, "Invalid batch body: " + ex.Message);
                        return;
                    }
                    _logger.LogWarning(ex, "Batch request body broke. RequestId: {RequestId}", batchId);
                    context.Abort();
                    return;
                }
                count++;
                string id = section.ContentId ?? count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string itemRequestId = batchId + ":" + id;
                BatchItemExecution execution = new(id, itemRequestId);
                run.Entries.Add(execution);

                if (run.Stop)
                {
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status424FailedDependency, ApiErrorCodes.BatchItemSkipped, "Skipped: an earlier batch item failed.");
                    continue;
                }
                if (count > _options.MaxItems)
                {
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status413PayloadTooLarge, ApiErrorCodes.BatchTooLarge, $"The batch has more than {_options.MaxItems} items.");
                    if (!run.ContinueOnError) run.Stop = true;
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

                BatchBufferedPart? error = null;
                PathString path = default;
                string queryString = string.Empty;
                if (headError is not null || head is null)
                    error = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, "Invalid batch item: " + headError);
                else
                {
                    int query = line.PathAndQuery.IndexOf('?');
                    string rawPath = query < 0 ? line.PathAndQuery : line.PathAndQuery.Substring(0, query);
                    string? targetError = ValidateTarget(head.StartLine);
                    path = targetError is null ? PathString.FromUriComponent("/" + rawPath) : default;
                    string relative = path.Value?.TrimStart('/') ?? string.Empty;
                    if (targetError is not null)
                        error = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, targetError);
                    else if (head.Headers.Any(x => IdentityHeaders.Contains(x.Key, StringComparer.OrdinalIgnoreCase)))
                        error = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed,
                            "Batch items share the identity of the batch request: remove the Authorization and Cookie headers from the item (send a separate batch per user).");
                    else if (path.Equals(_options.Path, StringComparison.OrdinalIgnoreCase))
                        error = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status400BadRequest, ApiErrorCodes.BatchNestedNotAllowed, "A batch item cannot be a batch.");
                    else if (_options.AllowedPathPrefixes.Count > 0 && !_options.AllowedPathPrefixes.Any(x => IsUnderPrefix(relative, x)))
                        error = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status403Forbidden, ApiErrorCodes.BatchPathNotAllowed, $"Path '/{relative}' is not allowed in a batch.");
                    else
                        queryString = query < 0 ? string.Empty : line.PathAndQuery.Substring(query);
                }
                if (error is not null)
                {
                    execution.Part = error;
                    if (!run.ContinueOnError) run.Stop = true;
                    continue;
                }

                // Too many downloads parked: send what is ready (and stream the held items) before starting more.
                if (run.Entries.Count(x => x.Gate is { IsHeld: true } && !x.Written) >= _options.MaxPendingStreams)
                {
                    if (!await FlushAsync(run, final: false)) return;
                }
                await run.Concurrency.WaitAsync(aborted);
                if (run.Stop)
                {
                    run.Concurrency.Release();
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status424FailedDependency, ApiErrorCodes.BatchItemSkipped, "Skipped: an earlier batch item failed.");
                    continue;
                }

                // Buffer a small body so the item can run while the next parts are read; a longer one is an upload.
                byte[] prefix = new byte[_options.MaxBufferedRequestSize + 1];
                int buffered = 0;
                int read;
                while (buffered < prefix.Length && (read = await section.Body.ReadAsync(prefix.AsMemory(buffered), aborted)) > 0) buffered += read;
                BatchItemRequestBody body = buffered < prefix.Length ? new(prefix, buffered, null) : new(prefix, buffered, section.Body);

                execution.Gate = new BatchItemGate(_options.PendingStreamTimeout);
                execution.Run = Task.Run(() => RunItemAsync(run, execution, body, head!, line.Method, path, queryString, line.PathAndQuery));
                if (body.IsUpload)
                {
                    // The next part follows this body on the wire.
                    await Task.WhenAny(body.Ended, execution.Settled);
                    if (aborted.IsCancellationRequested) return;
                }
            }
            if (!await FlushAsync(run, final: true)) return;
            await run.Writer.CompleteAsync(aborted);
        }

        /// <summary>
        /// Writes every finished part not written yet (wire order), then releases the held stream items one at a
        /// time (wire order), each streaming its part before the next. Final: first waits until every item finished
        /// or is held. False when the batch connection is gone.
        /// </summary>
        async Task<bool> FlushAsync(BatchRun run, bool final)
        {
            CancellationToken aborted = run.Context.RequestAborted;
            if (final) await Task.WhenAll(run.Entries.Select(x => x.Settled));
            foreach (BatchItemExecution entry in run.Entries)
            {
                if (entry.Written || entry.Gate is { IsHeld: true } || !entry.IsSettled || entry.Part is null) continue;
                await WritePartAsync(run.Writer, entry.Id, entry.Part, aborted);
                entry.Written = true;
            }
            foreach (BatchItemExecution entry in run.Entries)
            {
                if (entry.Written || entry.Gate is not { IsHeld: true }) continue;
                entry.Gate.Release();
                try { await entry.Run!; }
                catch (Exception ex) { _logger.LogDebug(ex, "Batch item ended with an error. RequestId: {RequestId}", entry.RequestId); }
                if (aborted.IsCancellationRequested) return false;
                // Failed while held (timeout, error before its head): its error part was made instead.
                if (entry.Part is not null) await WritePartAsync(run.Writer, entry.Id, entry.Part, aborted);
                entry.Written = true;
            }
            return !aborted.IsCancellationRequested;
        }

        static async Task WritePartAsync(BatchResponseWriter writer, string id, BatchBufferedPart part, CancellationToken cancellationToken)
        {
            await writer.WritePartHeadAsync(id, part.StatusCode, part.ReasonPhrase, part.Headers, cancellationToken);
            if (part.Body.Length > 0) await writer.WriteBodyAsync(part.Body, cancellationToken);
        }

        async Task RunItemAsync(BatchRun run, BatchItemExecution execution, BatchItemRequestBody body, ApplicationHttpHead head,
            string method, PathString path, string queryString, string pathAndQuery)
        {
            string itemRequestId = execution.RequestId;
            bool slotReleased = false;
            void ReleaseSlot()
            {
                if (slotReleased) return;
                slotReleased = true;
                run.Concurrency.Release();
            }
            // A held item does not take a concurrency slot.
            _ = execution.Gate!.Reached.ContinueWith(_ => { lock (execution) ReleaseSlot(); }, TaskScheduler.Default);

            // Items run concurrently: read the batch request only through the snapshot taken before they started
            // (reading HttpContext lazily creates features, which is not thread-safe).
            BatchRequestSnapshot outerRequest = run.Request;
            FeatureCollection features = new();
            foreach (KeyValuePair<Type, object> feature in outerRequest.SharedFeatures) features[feature.Key] = feature.Value;

            HeaderDictionary headers = new();
            foreach (KeyValuePair<string, StringValues> header in outerRequest.Headers)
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
            headers["Host"] = outerRequest.Host;

            BatchItemBodyControlFeature bodyControl = new() { AllowSynchronousIO = outerRequest.AllowSynchronousIO };
            features.Set<IHttpBodyControlFeature>(bodyControl);
            BatchItemMaxRequestBodySizeFeature sizeLimit = new(_options.MaxPartBodySize);
            features.Set<IHttpRequestFeature>(new HttpRequestFeature
            {
                Protocol = outerRequest.Protocol,
                Scheme = outerRequest.Scheme,
                Method = method,
                PathBase = outerRequest.PathBase,
                Path = path,
                QueryString = queryString,
                RawTarget = "/" + pathAndQuery,
                Headers = headers,
                Body = new BatchPartBodyStream(body, sizeLimit, bodyControl),
            });
            features.Set<IHttpMaxRequestBodySizeFeature>(sizeLimit);
            BatchItemResponseFeature response = new(run.Writer, execution.Id, bodyControl, execution.Gate, _options.MaxBufferedResponseSize);
            features.Set<IHttpResponseFeature>(response);
            features.Set<IHttpResponseBodyFeature>(response);
            using BatchItemLifetimeFeature lifetime = new(outerRequest.Lifetime, () => response.IsOnWire);
            features.Set<IHttpRequestLifetimeFeature>(lifetime);
            features.Set<IHttpRequestIdentifierFeature>(new HttpRequestIdentifierFeature { TraceIdentifier = itemRequestId });
            features.Set<IItemsFeature>(new ItemsFeature());
            // Authentication added after UseTqkBatch runs again per item (from the inherited headers) and replaces it.
            features.Set<IHttpAuthenticationFeature>(new HttpAuthenticationFeature { User = outerRequest.User });

            int status = StatusCodes.Status500InternalServerError;
            try
            {
                await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
                features.Set<IServiceProvidersFeature>(new ServiceProvidersFeature { RequestServices = scope.ServiceProvider });

                DefaultHttpContext child = new(features);
                child.Items[HttpContextRequestIdExtensions.RequestIdItemKey] = itemRequestId;
                child.Response.Headers[run.Envelope.RequestIdHeader] = itemRequestId;

                // Each item runs in its own async flow (Task.Run), so pointing IHttpContextAccessor at the item here is
                // seen by the item only, not by the other items running at the same time.
                IHttpContextAccessor? accessor = outerRequest.Accessor;
                if (accessor is not null) accessor.HttpContext = child;
                try
                {
                    await _next(child);
                    if (lifetime.IsAborted) throw new OperationCanceledException("The batch item aborted itself.");
                    await response.CompleteAsync();
                    status = response.StatusCode;
                    if (!response.IsOnWire) execution.Part = response.TakeBufferedPart();
                }
                catch (Exception ex)
                {
                    if (response.IsOnWire || outerRequest.Lifetime.RequestAborted.IsCancellationRequested)
                    {
                        // A truncated part must not look complete: the client fails this item and every later one.
                        _logger.LogError(ex, "Batch item failed after its response started. RequestId: {RequestId}", itemRequestId);
                        outerRequest.Lifetime.Abort();
                        return;
                    }
                    if (execution.Gate.TimedOut)
                    {
                        _logger.LogWarning(ex, "Batch item timed out waiting to stream its response. RequestId: {RequestId}", itemRequestId);
                        status = StatusCodes.Status504GatewayTimeout;
                        execution.Part = ErrorPart(run.Envelope, itemRequestId, status, ApiErrorCodes.InternalError,
                            "The batch item waited too long to send its stream; send it in a separate request or a smaller batch.");
                    }
                    else
                    {
                        _logger.LogError(ex, "Batch item failed. RequestId: {RequestId}", itemRequestId);
                        execution.Part = ErrorPart(run.Envelope, itemRequestId, status, ApiErrorCodes.InternalError,
                            ViewModels.AspNetCore.Middleware.ApiExceptionWrapperMiddleware.DefaultErrorMessage);
                    }
                }
                finally
                {
                    if (accessor is not null) accessor.HttpContext = null;
                    Exception? callbackError = await response.FireOnCompletedAsync();
                    if (callbackError is not null)
                        _logger.LogError(callbackError, "OnCompleted callback of batch item failed. RequestId: {RequestId}", itemRequestId);
                }
            }
            finally
            {
                body.MarkEnded();
                int final = execution.Gate.IsHeld ? execution.Gate.StatusCode : status;
                if (execution.Part is not null) final = execution.Part.StatusCode;
                if (final >= 400 && !run.ContinueOnError) run.Stop = true;
                lock (execution) ReleaseSlot();
            }
        }

        static BatchRequestSnapshot CreateSnapshot(HttpContext context)
            => new()
            {
                SharedFeatures = SharedFeatures
                    .Select(x => new KeyValuePair<Type, object?>(x, context.Features[x]))
                    .Where(x => x.Value is not null)
                    .Select(x => new KeyValuePair<Type, object>(x.Key, x.Value!))
                    .ToList(),
                Headers = context.Request.Headers.ToList(),
                Host = context.Request.Headers.Host,
                Protocol = context.Request.Protocol,
                Scheme = context.Request.Scheme,
                PathBase = context.Request.PathBase,
                User = context.User,
                Accessor = context.RequestServices.GetService<IHttpContextAccessor>(),
                AllowSynchronousIO = context.Features.Get<IHttpBodyControlFeature>()?.AllowSynchronousIO ?? false,
                Lifetime = context.Features.Get<IHttpRequestLifetimeFeature>() ?? throw new InvalidOperationException("The server offers no IHttpRequestLifetimeFeature."),
            };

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

        static BatchBufferedPart ErrorPart(TqkApiEnvelopeOptions envelope, string itemRequestId, int statusCode, string code, string message)
        {
            ApiErrorResponse error = ApiErrorResponse.Create(itemRequestId, ApiError.Create(code, message));
            return new BatchBufferedPart
            {
                StatusCode = statusCode,
                Headers = new HeaderDictionary
                {
                    [envelope.RequestIdHeader] = itemRequestId,
                    ["Content-Type"] = "application/json; charset=utf-8",
                },
                Body = System.Text.Encoding.UTF8.GetBytes(envelope.SerializeError(error)),
            };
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
