using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using TqkLibrary.Asp.ToolKit.ViewModels.Batch;

namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>
    /// Collects requests and sends them as ONE <see cref="BatchRequest"/>. Each <see cref="Add"/> returns a handle
    /// whose result is available after <see cref="SendAsync"/>; a failing item throws only from its own handle.
    /// Not thread-safe; a builder is sent once. The server runs the items in order and does NOT roll back earlier
    /// items when a later one fails.
    /// </summary>
    public sealed class BatchBuilder
    {
        readonly BaseApi _api;
        readonly string _batchPath;
        readonly List<BatchItemHandle> _items = new();
        readonly HashSet<string> _ids = new(StringComparer.Ordinal);
        bool _isSent;

        internal BatchBuilder(BaseApi api, string batchPath)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            if (string.IsNullOrWhiteSpace(batchPath)) throw new ArgumentNullException(nameof(batchPath));
            _batchPath = batchPath;
        }

        /// <summary>Sent as <see cref="BatchRequest.ContinueOnError"/>; null uses the server default (true).</summary>
        public bool? ContinueOnError { get; set; }

        /// <summary>Number of items added.</summary>
        public int Count => _items.Count;

        /// <summary>
        /// Adds a request (exported with <see cref="RequestBuilder.ToBatchItem"/>, so it must have a JSON body or none).
        /// </summary>
        /// <param name="request">Request built by the same client (its JSON settings read the results).</param>
        /// <param name="id">Item id, unique in the batch; default is the 1-based position.</param>
        /// <exception cref="InvalidOperationException">Already sent, or the request cannot be batched.</exception>
        /// <exception cref="ArgumentException">Duplicate id, or a request of another client.</exception>
        public BatchItemHandle Add(RequestBuilder request, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (_isSent) throw new InvalidOperationException("The batch was already sent.");
            if (!ReferenceEquals(request.BaseApi, _api))
                throw new ArgumentException("The request was built by another client.", nameof(request));
            if (id is null)
            {
                // Next free position number: an explicit id may already use it.
                int position = _items.Count + 1;
                while (_ids.Contains(position.ToString(System.Globalization.CultureInfo.InvariantCulture))) position++;
                id = position.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (_ids.Contains(id))
            {
                throw new ArgumentException($"Duplicate batch item id '{id}'.", nameof(id));
            }
            // Export first: a request that cannot be batched must not reserve its id.
            BatchItemHandle handle = new(request.ToBatchItem(id), _api.DefaultJsonSerializerSettings);
            _ids.Add(id);
            _items.Add(handle);
            return handle;
        }

        /// <summary>Sends every item in one request to the batch path and completes the handles.</summary>
        /// <exception cref="ApiException{T}">The batch itself was rejected (e.g. too many items); <c>Body</c> is the <see cref="ApiErrorResponse"/>.</exception>
        /// <exception cref="ApiException">The response body is empty.</exception>
        /// <exception cref="InvalidOperationException">No items, or already sent.</exception>
        public async Task<BatchResponse> SendAsync(CancellationToken cancellationToken = default)
        {
            if (_isSent) throw new InvalidOperationException("The batch was already sent.");
            if (_items.Count == 0) throw new InvalidOperationException("The batch has no items.");
            _isSent = true;

            BatchRequest batchRequest = new()
            {
                Items = _items.Select(x => x.Request).ToList(),
                ContinueOnError = ContinueOnError,
            };
            BatchResponse? response = await _api.CreateRequest()
                .WithUrlPostJson(_batchPath, batchRequest)
                .ExecuteAsync<BatchResponse, ApiErrorResponse>(cancellationToken)
                .ConfigureAwait(false);
            if (response?.Items is null)
                throw new ApiException("Successful batch response but the body is empty, cannot read BatchResponse.");

            Dictionary<string, BatchResponseItem> byId = new(StringComparer.Ordinal);
            foreach (BatchResponseItem item in response.Items)
                byId.TryAdd(item.Id, item);
            foreach (BatchItemHandle handle in _items)
                handle.Complete(byId.GetValueOrDefault(handle.Id), response.RequestId);
            return response;
        }
    }
}
