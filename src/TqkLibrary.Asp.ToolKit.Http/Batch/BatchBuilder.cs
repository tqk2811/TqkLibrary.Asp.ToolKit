using System.Globalization;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Collects requests and sends them as ONE <c>multipart/mixed</c> request to the server batch endpoint, which
    /// runs them in the order they arrive. Each <see cref="Add"/> returns a handle; results come from the
    /// <see cref="BatchResult"/> returned by <see cref="SendAsync"/>.
    /// <para>
    /// Stream items (a non-JSON request body, or a handle switched with <see cref="BatchItemHandle.AsStream"/>) are
    /// moved to the END of the batch, after every JSON item, keeping their relative order: they therefore RUN after
    /// JSON items added later. JSON items are read during <see cref="SendAsync"/>; stream items are read from the
    /// connection one after another, in wire order.
    /// </para>
    /// <para>
    /// One identity per batch: every item runs as the batch request (its bearer token, <c>Authorization</c> and
    /// <c>Cookie</c>); items never carry their own. Use separate batches for different users.
    /// </para>
    /// Not thread-safe; a builder is sent once. Items are NOT atomic: nothing is rolled back when one fails.
    /// For plain concurrency, await normal calls with <c>Task.WhenAll</c> instead (HTTP/2 multiplexes them).
    /// </summary>
    public sealed class BatchBuilder
    {
        readonly BaseApi _api;
        readonly string _batchPath;
        readonly List<BatchItemHandle> _items = new();
        readonly HashSet<string> _ids = new(StringComparer.Ordinal);

        internal BatchBuilder(BaseApi api, string batchPath)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            if (string.IsNullOrWhiteSpace(batchPath)) throw new ArgumentNullException(nameof(batchPath));
            _batchPath = batchPath;
        }

        /// <summary>Sent as <see cref="BatchWireConstants.ContinueOnErrorHeader"/>; null uses the server default (true).</summary>
        public bool? ContinueOnError { get; set; }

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
            CheckIdentity(request, "Authorization", (_api.Bearer ?? _api._httpClient.DefaultRequestHeaders.Authorization)?.ToString());
            CheckIdentity(request, "Cookie", _api._httpClient.DefaultRequestHeaders.TryGetValues("Cookie", out IEnumerable<string>? cookies) ? string.Join("; ", cookies) : null);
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
            BatchItemHandle handle = new(this, request.ToBatchPart(id), _api.JsonSerializerOptions);
            _ids.Add(id);
            _items.Add(handle);
            return handle;
        }

        internal static bool IsIdentityHeader(string name)
            => string.Equals(name, "Authorization", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "Cookie", StringComparison.OrdinalIgnoreCase);

        // An item header equal to the batch's own is dropped (ToBatchPart never copies it); a different one would mean another user.
        static void CheckIdentity(RequestBuilder request, string header, string? batchValue)
        {
            string? value = request.GetHeader(header);
            if (value is not null && !string.Equals(value, batchValue, StringComparison.Ordinal))
                throw new ArgumentException(
                    $"The request has its own '{header}' header: batch items share the identity of the batch request. Send a separate batch per user.",
                    nameof(request));
        }

        /// <summary>
        /// Sends every item in one request, reads the JSON items and returns the result that owns the response.
        /// Dispose the result when done (it holds the connection while stream items are pending).
        /// </summary>
        /// <exception cref="ApiException{T}">The batch itself was rejected; <c>ApiError</c> carries the reason.</exception>
        /// <exception cref="ApiException">The response is not a multipart/mixed batch.</exception>
        /// <exception cref="InvalidOperationException">No items, or already sent.</exception>
        public async Task<BatchResult> SendAsync(CancellationToken cancellationToken = default)
        {
            if (IsSent) throw new InvalidOperationException("The batch was already sent.");
            if (_items.Count == 0) throw new InvalidOperationException("The batch has no items.");
            IsSent = true;

            // JSON items first, then stream items, each group in Add order.
            List<BatchItemHandle> order = _items.Where(x => !x.IsStreamItem).Concat(_items.Where(x => x.IsStreamItem)).ToList();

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
                BatchResult result = new(response, content, stream, boundary, order);
                foreach (BatchItemHandle handle in order) handle.Result = result;
                await result.ReadJsonItemsAsync(cancellationToken).ConfigureAwait(false);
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
