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
    /// Items are independent: the batch gives no order between them, parts are matched by Content-ID. A writer
    /// beside the read loop writes each buffered (JSON and error) part as soon as it is finished and no item is
    /// streaming; held stream items are released one at a time, each streaming its part directly. See the package
    /// README for details.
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
            BatchRun run = new(context, envelope, new BatchResponseWriter(context), continueOnError, _options.MaxConcurrency,
                _options.PendingStreamTimeout, CreateSnapshot(context)) { BatchId = context.GetRequestId() };
            try
            {
                await RunPartsAsync(run, boundary);
            }
            finally
            {
                // Whatever happened, no item may stay parked at its gate and the writer must stop.
                run.Break();
                run.NotifyChanged();
                BatchItemExecution[] entries = run.Snapshot();
                foreach (BatchItemExecution entry in entries) entry.Gate?.Cancel();
                foreach (BatchItemExecution entry in entries)
                {
                    if (entry.Run is null) continue;
                    try { await entry.Run; }
                    catch (Exception ex) { _logger.LogDebug(ex, "Batch item ended with an error. RequestId: {RequestId}", entry.RequestId); }
                }
                if (run.Pump is not null) await run.Pump;
                run.Concurrency.Dispose();
            }
        }

        async Task RunPartsAsync(BatchRun run, string boundary)
        {
            HttpContext context = run.Context;
            string batchId = run.BatchId;
            CancellationToken aborted = run.Aborted;
            MultipartMixedReader reader = new(context.Request.Body, boundary);
            // The writer runs beside this loop: finished parts go out while later parts are still read.
            run.Pump = Task.Run(() => PumpAsync(run));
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
                catch (Exception ex) when (IsBrokenBody(ex))
                {
                    await OnBrokenBodyAsync(run, ex);
                    return;
                }
                count++;
                string id = section.ContentId ?? count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string itemRequestId = batchId + ":" + id;
                BatchItemExecution execution = new(id, itemRequestId);

                if (run.Stop)
                {
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status424FailedDependency, ApiErrorCodes.BatchItemSkipped, "Skipped: an earlier batch item failed.");
                    AddPart(run, execution);
                    continue;
                }
                if (count > _options.MaxItems)
                {
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status413PayloadTooLarge, ApiErrorCodes.BatchTooLarge, $"The batch has more than {_options.MaxItems} items.");
                    if (!run.ContinueOnError) run.Stop = true;
                    AddPart(run, execution);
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
                catch (Exception ex) when (IsBrokenBody(ex))
                {
                    await OnBrokenBodyAsync(run, ex);
                    return;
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
                    AddPart(run, execution);
                    continue;
                }

                // Hard bound on held items: only items in flight (running, held or streaming) can reach their gate, so
                // keep them below MaxPendingStreams. While waiting, the writer streams a held item to make room.
                while (true)
                {
                    Task changed = run.LoopSignal.WaitAsync();
                    if (run.InFlight() < _options.MaxPendingStreams) break;
                    if (run.Pump.IsCompleted) return;
                    run.LoopWaiting = true;
                    run.PumpSignal.Set();
                    await changed.WaitAsync(aborted);
                }
                run.LoopWaiting = false;
                await run.Concurrency.WaitAsync(aborted);
                if (run.Stop)
                {
                    run.Concurrency.Release();
                    execution.Part = ErrorPart(run.Envelope, itemRequestId, StatusCodes.Status424FailedDependency, ApiErrorCodes.BatchItemSkipped, "Skipped: an earlier batch item failed.");
                    AddPart(run, execution);
                    continue;
                }

                // Buffer a small body so the item can run while the next parts are read; a longer one is an upload.
                BatchItemRequestBody body;
                try
                {
                    body = await BufferBodyAsync(section.Body, _options.MaxBufferedRequestSize, head!.GetHeader("Content-Length"), aborted);
                }
                catch (Exception ex) when (IsBrokenBody(ex))
                {
                    run.Concurrency.Release();
                    await OnBrokenBodyAsync(run, ex);
                    return;
                }

                execution.Gate = new BatchItemGate(run.Clock);
                execution.Body = body;
                // The item gets its own async flow, without the batch's: setting IHttpContextAccessor in a flow copied
                // from the batch would clear the HttpContext the batch request (and the middlewares before
                // UseTqkBatch) still see. RunItemAsync restores the activity and cultures.
                using (ExecutionContext.SuppressFlow())
                {
                    Task<Task> start = new(() => RunItemAsync(run, execution, body, head!, line.Method, path, queryString, line.PathAndQuery));
                    execution.Run = start.Unwrap();
                    start.Start(TaskScheduler.Default);
                }
                _ = execution.Run.ContinueWith(_ => run.NotifyChanged(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                AddPart(run, execution);
                if (body.IsUpload)
                {
                    // The next part follows this body on the wire, and only one reader may use it: wait until the item
                    // read its body to the end or finished. If it starts its response before, the writer streams it at
                    // once (it is never held while it still needs the batch body).
                    await Task.WhenAny(body.Ended, execution.Run, run.Pump);
                    if (aborted.IsCancellationRequested || !body.Ended.IsCompleted) return;
                }
            }
            run.ReadingDone = true;
            run.NotifyChanged();
            if (!await run.Pump) return;
            await run.Writer.CompleteAsync(aborted);
        }

        static void AddPart(BatchRun run, BatchItemExecution execution)
        {
            run.Add(execution);
            run.NotifyChanged();
        }

        static bool IsBrokenBody(Exception ex) => ex is FormatException or IOException or BadHttpRequestException;

        /// <summary>
        /// The batch request body broke (bad multipart, connection error, request size limit): it cannot be
        /// resynchronized. Answers with a 400 batch error when nothing was written yet, else aborts the connection.
        /// </summary>
        async Task OnBrokenBodyAsync(BatchRun run, Exception ex)
        {
            bool nothingWritten = run.Break();
            run.NotifyChanged();
            if (nothingWritten && !run.Aborted.IsCancellationRequested)
            {
                // Let the running items finish before answering with a batch level error.
                BatchItemExecution[] entries = run.Snapshot();
                foreach (BatchItemExecution entry in entries) entry.Gate?.Cancel();
                await Task.WhenAll(entries.Where(x => x.Run is not null).Select(x => x.Run!.ContinueWith(_ => { }, TaskScheduler.Default)));
                await run.Pump!;
                await WriteBatchErrorAsync(run.Context, run.Envelope, StatusCodes.Status400BadRequest, ApiErrorCodes.ValidationFailed, "Invalid batch body: " + ex.Message);
                return;
            }
            _logger.LogWarning(ex, "Batch request body broke. RequestId: {RequestId}", run.BatchId);
            run.Context.Abort();
        }

        /// <summary>
        /// Reads up to <paramref name="max"/> + 1 bytes of a part body (sized by its Content-Length, growing when it
        /// is absent or wrong): a body that fits is buffered whole, a longer one is an upload.
        /// </summary>
        static async Task<BatchItemRequestBody> BufferBodyAsync(Stream section, int max, string? contentLength, CancellationToken cancellationToken)
        {
            int limit = max == int.MaxValue ? int.MaxValue : max + 1;
            int size = long.TryParse(contentLength, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long declared)
                ? (int)Math.Min(limit, declared < limit ? declared + 1 : limit)
                : Math.Min(limit, 4096);
            byte[] buffer = new byte[size];
            int length = 0;
            while (length < limit)
            {
                if (length == buffer.Length) Array.Resize(ref buffer, (int)Math.Min(limit, Math.Max(4096L, buffer.Length * 2L)));
                int read = await section.ReadAsync(buffer.AsMemory(length), cancellationToken);
                if (read == 0) break;
                length += read;
            }
            return length < limit ? new BatchItemRequestBody(buffer, length, null) : new BatchItemRequestBody(buffer, length, section);
        }

        /// <summary>
        /// The writer. Writes every finished part as soon as no item is streaming, in wire order, and releases a held
        /// item (one at a time, each streaming its part before anything else is written) when: it is an upload that
        /// still needs the batch body, the read loop waits for room under MaxPendingStreams, or every item finished
        /// or is held after the last part was read. False when the batch connection is gone or the body broke.
        /// </summary>
        async Task<bool> PumpAsync(BatchRun run)
        {
            CancellationToken aborted = run.Aborted;
            try
            {
                while (true)
                {
                    Task changed = run.PumpSignal.WaitAsync();
                    if (run.Broken || aborted.IsCancellationRequested) return false;
                    // Read before the snapshot: once true, the snapshot holds every item.
                    bool readingDone = run.ReadingDone;
                    BatchItemExecution[] entries = run.Snapshot();
                    foreach (BatchItemExecution entry in entries)
                    {
                        if (entry.Written || entry.Part is not BatchBufferedPart part || entry.Run is { IsCompleted: false }) continue;
                        if (!run.TryCommit()) return false;
                        await WritePartAsync(run.Writer, entry.Id, part, aborted);
                        entry.Written = true;
                        run.Clock.Progress();
                    }

                    BatchItemExecution? next = PickRelease(run, entries, readingDone);
                    if (next is not null)
                    {
                        if (!run.TryCommit()) return false;
                        next.Released = true;
                        run.Clock.Pause();
                        next.Gate!.Release();
                        try { await next.Run!; }
                        catch (Exception ex) { _logger.LogDebug(ex, "Batch item ended with an error. RequestId: {RequestId}", next.RequestId); }
                        run.Clock.Resume();
                        if (aborted.IsCancellationRequested) return false;
                        // Failed while held (timeout, error before its head): its error part was made instead.
                        if (next.Part is BatchBufferedPart failed) await WritePartAsync(run.Writer, next.Id, failed, aborted);
                        next.Written = true;
                        run.NotifyChanged();
                        continue;
                    }

                    if (readingDone && entries.All(x => x.Written)) return true;
                    await changed;
                }
            }
            catch (Exception ex)
            {
                if (!aborted.IsCancellationRequested) _logger.LogWarning(ex, "Writing the batch response failed. RequestId: {RequestId}", run.BatchId);
                run.Context.Abort();
                return false;
            }
            finally
            {
                run.LoopSignal.Set();
            }
        }

        static BatchItemExecution? PickRelease(BatchRun run, BatchItemExecution[] entries, bool readingDone)
        {
            BatchItemExecution? first = null;
            foreach (BatchItemExecution entry in entries)
            {
                if (!entry.IsWaitingAtGate) continue;
                // Held before it read its whole body: it is the only reader of the batch body now, stream it at once.
                if (entry.Body is { IsUpload: true } body && !body.Ended.IsCompleted) return entry;
                first ??= entry;
            }
            if (first is null) return null;
            if (run.LoopWaiting) return first;
            // Every item finished or is held, and every finished part is already written (one that finished after
            // this round wrote the parts goes first, in the next round).
            if (readingDone && entries.All(x => x.Written || x.IsWaitingAtGate)) return first;
            return null;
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
            BatchRequestSnapshot outerRequest = run.Request;
            // Runs without the batch's execution context (see RunPartsAsync): restore what the item should inherit.
            System.Diagnostics.Activity.Current = outerRequest.Activity;
            System.Globalization.CultureInfo.CurrentCulture = outerRequest.Culture;
            System.Globalization.CultureInfo.CurrentUICulture = outerRequest.UICulture;

            bool slotReleased = false;
            void ReleaseSlot()
            {
                if (slotReleased) return;
                slotReleased = true;
                run.Concurrency.Release();
            }
            BatchItemGate gate = execution.Gate!;
            // A held item does not take a concurrency slot. A failed one stops the batch before the slot is given back,
            // so the next item is skipped.
            _ = gate.Reached.ContinueWith(_ =>
            {
                if (gate.StatusCode >= 400 && !run.ContinueOnError) run.Stop = true;
                lock (execution) ReleaseSlot();
                run.NotifyChanged();
            }, TaskScheduler.Default);

            // Items run concurrently: read the batch request only through the snapshot taken before they started
            // (reading HttpContext lazily creates features, which is not thread-safe).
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
            BatchItemResponseFeature response = new(run.Writer, execution.Id, bodyControl, gate, _options.MaxBufferedResponseSize);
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

                // Each item runs in its own async flow, not copied from the batch's (see RunPartsAsync), so pointing
                // IHttpContextAccessor at the item here is seen by the item only and leaves the batch request's alone.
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
                    if (gate.TimedOut)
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
                int final = gate.IsHeld ? gate.StatusCode : status;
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
                Activity = System.Diagnostics.Activity.Current,
                Culture = System.Globalization.CultureInfo.CurrentCulture,
                UICulture = System.Globalization.CultureInfo.CurrentUICulture,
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
