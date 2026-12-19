using System.Globalization;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Collects requests and sends them as ONE <c>multipart/mixed</c> request to the server batch endpoint. Each
    /// <see cref="Add"/> returns a handle; results come from the <see cref="BatchResult"/> returned by
    /// <see cref="SendAsync"/>.
    /// <para>
    /// Items are INDEPENDENT: the batch gives no order or dependency between them (the server runs them
    /// concurrently). Operations that depend on each other (upload, then attach metadata) must be separate calls.
    /// </para>
    /// <para>
    /// Upload items (a streamed request body) are sent at the END of the request, in Add order; every other item
    /// keeps its Add order. The server answers in its own order (JSON parts first, then downloads); parts are
    /// matched by <c>Content-ID</c>. JSON results arriving before the first download are read during
    /// <see cref="SendAsync"/>; downloads are read forward-only, see <see cref="BatchResult"/>.
    /// </para>
    /// <para>
    /// One identity per batch: every item runs as the batch request (its bearer token, <c>Authorization</c> and
    /// <c>Cookie</c>); items never carry their own. Use separate batches for different users.
    /// </para>
    /// Not thread-safe; a builder is sent once. Items are NOT atomic: nothing is rolled back when one fails.
    /// For plain concurrency, await normal calls with <c>Task.WhenAll</c> instead (HTTP/2 multiplexes them).
    /// </summary>
    public class BatchBuilder
    {
        readonly BaseApi _api;
        readonly string _batchPath;
        readonly List<BatchItemHandle> _items = new();
        readonly HashSet<string> _ids = new(StringComparer.Ordinal);

        /// <summary>Creates a batch for <paramref name="api"/>; typed batches generated for a contract client derive from it.</summary>
        /// <param name="api">Client whose requests are added.</param>
        /// <param name="batchPath">Batch endpoint path relative to the client base address.</param>
        protected internal BatchBuilder(BaseApi api, string batchPath)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            if (string.IsNullOrWhiteSpace(batchPath)) throw new ArgumentNullException(nameof(batchPath));
            _batchPath = batchPath;
        }

        /// <summary>Sent as <see cref="BatchWireConstants.ContinueOnErrorHeader"/>; null uses the server default (true).</summary>
        public bool? ContinueOnError { get; set; }

        /// <summary>Largest JSON (or error) part body buffered by the result; a larger one fails only its item. Default 32 MiB.</summary>
        public long MaxBufferedPartSize { get; set; } = 32L * 1024 * 1024;

        /// <summary>
        /// Most bytes drained when a download stream is disposed before its end while later items are still unread;
        /// default 1 MiB. Past it the rest of the batch response is dropped: every unread item fails.
        /// <see cref="BatchItemHandle.Skip"/> always drains the whole part (it asks for that).
        /// </summary>
        public long MaxDrainBytes { get; set; } = 1024 * 1024;

        /// <summary>The client whose requests are added.</summary>
        protected BaseApi Api => _api;

        /// <summary>Number of items added.</summary>
        public int Count => _items.Count;

        internal bool IsSent { get; private set; }

        /// <summary>Adds a request; it is exported with <see cref="RequestBuilder.ToBatchPart"/> right away.</summary>
        /// <param name="request">Request built by the same client.</param>
        /// <param name="id">Item id, unique in the batch; default is the next free 1-based position.</param>
        /// <exception cref="InvalidOperationException">Already sent, or the request has no url/method.</exception>
        /// <exception cref="ArgumentException">
        /// Duplicate id, a request of another client, or a request whose <c>Authorization</c>/<c>Cookie</c> header
        /// differs from the batch request's own (items share the batch identity).
        /// </exception>
        public BatchItemHandle Add(RequestBuilder request, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (IsSent) throw new InvalidOperationException("The batch was already sent.");
            if (!ReferenceEquals(request.BaseApi, _api))
                throw new ArgumentException("The request was built by another client.", nameof(request));
            string? itemAuthorization = request.GetHeader("Authorization");
            string? itemCookie = request.GetHeader("Cookie");
            CheckIdentity(itemAuthorization, "Authorization", BatchAuthorization(), nameof(request));
            CheckIdentity(itemCookie, "Cookie", BatchCookie(), nameof(request));
            if (id is null)
            {
                // Next free position number: an explicit id may already use it.
                int position = _items.Count + 1;
                while (_ids.Contains(position.ToString(CultureInfo.InvariantCulture))) position++;
                id = position.ToString(CultureInfo.InvariantCulture);
            }
            else if (_ids.Contains(id))
            {
                throw new ArgumentException($"Duplicate batch item id '{id}'.", nameof(id));
            }
            // Export first: a request that cannot be exported must not reserve its id.
            BatchItemHandle handle = new(this, request.ToBatchPart(id), _api.JsonSerializerOptions)
            {
                ItemAuthorization = itemAuthorization,
                ItemCookie = itemCookie,
            };
            _ids.Add(id);
            _items.Add(handle);
            return handle;
        }

        internal static bool IsIdentityHeader(string name)
            => string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Cookie", StringComparison.OrdinalIgnoreCase);

        string? BatchAuthorization() => (_api.Bearer ?? _api._httpClient.DefaultRequestHeaders.Authorization)?.ToString();

        string? BatchCookie() => _api._httpClient.DefaultRequestHeaders.TryGetValues("Cookie", out IEnumerable<string>? cookies) ? string.Join("; ", cookies) : null;

        // An item header equal to the batch's own is dropped (ToBatchPart never copies it); a different one would mean another user.
        static void CheckIdentity(string? value, string header, string? batchValue, string paramName)
        {
            if (value is not null && !string.Equals(value, batchValue, StringComparison.Ordinal))
                throw new ArgumentException(
                    $"The request has its own '{header}' header: batch items share the identity of the batch request. Send a separate batch per user.",
                    paramName);
        }

        /// <summary>
        /// Sends every item in one request, reads the JSON items that arrive before the first download, and returns
        /// the result that owns the response. <c>OnBeforeRequestAsync</c>/<c>OnAfterRequestAsync</c> of the client run
        /// once for the batch request, not per item.
        /// Dispose the result when done (it holds the connection while stream items are pending).
        /// </summary>
        /// <exception cref="ApiException{T}">The batch itself was rejected; <c>ApiError</c> carries the reason.</exception>
        /// <exception cref="ApiException">The response is not a multipart/mixed batch.</exception>
        /// <exception cref="InvalidOperationException">No items, already sent, or an item's own identity header no longer matches the batch's.</exception>
        public async Task<BatchResult> SendAsync(CancellationToken cancellationToken = default)
        {
            if (IsSent) throw new InvalidOperationException("The batch was already sent.");
            if (_items.Count == 0) throw new InvalidOperationException("The batch has no items.");
            // The token or default headers may have changed since Add: an item's own identity header must still be the batch's.
            // (Headers added later by OnBeforeRequestAsync or a CookieContainer are not visible here.)
            string? authorization = BatchAuthorization();
            string? cookie = BatchCookie();
            foreach (BatchItemHandle item in _items)
            {
                if (item.ItemAuthorization is not null && !string.Equals(item.ItemAuthorization, authorization, StringComparison.Ordinal)
                    || item.ItemCookie is not null && !string.Equals(item.ItemCookie, cookie, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"Batch item '{item.Id}' has its own Authorization or Cookie header that no longer matches the batch identity (the token changed after Add). Send a separate batch per user.");
            }
            IsSent = true;

            // Uploads last (their bodies are read from the connection in order); everything else in Add order.
            List<BatchItemHandle> order = _items.Where(x => !x.IsUpload).Concat(_items.Where(x => x.IsUpload)).ToList();

            MultipartContent content = MultipartMixedWriter.CreateContent(order.Select(x => new KeyValuePair<string, HttpContent>(
                x.Id,
                ApplicationHttpContent.CreateRequest(x.Part.Method, x.Part.PathAndQuery, x.Part.Headers, x.Part.Content, x.Part.DisposeContent))));
            RequestBuilder request = _api.CreateRequest()
                .WithUrl(_batchPath, HttpMethod.Post)
                .WithBody(content, dispose: false) // still being sent while the response streams back: BatchResult disposes it
                .WithHeader("Accept", BatchWireConstants.MultipartMixed + ", application/json")
                .WithCompletionOption(HttpCompletionOption.ResponseHeadersRead);
            if (ContinueOnError is bool continueOnError)
                request.WithHeader(BatchWireConstants.ContinueOnErrorHeader, continueOnError ? "true" : "false");

            HttpResponseMessage response;
            try
            {
                response = await request.ExecuteAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                content.Dispose();
                throw;
            }
            try
            {
                if (!response.IsSuccessStatusCode)
                {
                    string errorBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    throw request.CreateApiException<ApiErrorResponse>(response, errorBody, null);
                }

                string boundary;
                try
                {
                    boundary = MultipartMixedWriter.GetBoundary(response.Content.Headers.ContentType?.ToString());
                }
                catch (FormatException ex)
                {
                    throw new ApiException($"Invalid batch response: {ex.Message}", ex)
                    {
                        Kind = Enums.ApiErrorKind.DeserializeFailed,
                        StatusCode = response.StatusCode,
                        RequestMethod = HttpMethod.Post,
                        RequestUri = response.RequestMessage?.RequestUri,
                    };
                }

                Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                BatchResult result = new(response, content, stream, boundary, order, MaxBufferedPartSize, MaxDrainBytes);
                foreach (BatchItemHandle handle in order) handle.Result = result;
                await result.ReadBufferedItemsAsync(cancellationToken).ConfigureAwait(false);
                return result;
            }
            catch
            {
                response.Dispose();
                content.Dispose();
                throw;
            }
        }
    }
}
