namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>Typed result of a batch item.</summary>
    public sealed class BatchResultHandle<T>
    {
        readonly Func<T> _read;

        internal BatchResultHandle(BatchItemHandle item, Func<T> read)
        {
            Item = item;
            _read = read;
        }

        /// <summary>The untyped item (id, raw response).</summary>
        public BatchItemHandle Item { get; }

        /// <summary>Result of the item.</summary>
        /// <exception cref="InvalidOperationException">The batch has not been sent yet.</exception>
        /// <exception cref="Exceptions.ApiException{T}">The item failed; <c>Body</c>/<c>ApiError</c> carry the server error.</exception>
        /// <exception cref="Exceptions.ApiException">The item succeeded but the body could not be read, or the server did not answer it.</exception>
        public T GetResult() => _read();
    }
}
