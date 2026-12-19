using TqkLibrary.Asp.ToolKit.Http.Batch;

namespace TqkLibrary.Asp.ToolKit.Http.Requests.Helpers
{
    /// <summary>Adds prepared contract requests to a batch with the matching typed handle.</summary>
    public static class ApiRequestBatchExtensions
    {
        /// <summary>Adds a JSON item; same as <c>batch.Add(request.Builder, id).As&lt;T&gt;()</c>.</summary>
        public static BatchResultHandle<T> Add<T>(this BatchBuilder batch, ApiRequest<T> request, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(batch);
            ArgumentNullException.ThrowIfNull(request);
            return batch.Add(request.Builder, id).As<T>();
        }

        /// <summary>Adds an item without result data; same as <c>batch.Add(request.Builder, id).AsVoid()</c>.</summary>
        public static BatchVoidResultHandle Add(this BatchBuilder batch, ApiVoidRequest request, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(batch);
            ArgumentNullException.ThrowIfNull(request);
            return batch.Add(request.Builder, id).AsVoid();
        }

        /// <summary>
        /// Adds a download item, moved to the end of the batch; same as <c>batch.Add(request.Builder, id).AsStream()</c>.
        /// </summary>
        public static BatchStreamHandle Add(this BatchBuilder batch, ApiStreamRequest request, string? id = null)
        {
            ArgumentNullException.ThrowIfNull(batch);
            ArgumentNullException.ThrowIfNull(request);
            return batch.Add(request.Builder, id).AsStream();
        }
    }
}
