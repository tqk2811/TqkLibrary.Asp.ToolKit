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

        /// <summary>Discards the item without reading it; see <see cref="BatchItemHandle.Skip"/>.</summary>
        public void Skip() => Item.Skip();

        /// <summary>Result of an item already read (every JSON item is read by <see cref="BatchBuilder.SendAsync"/>).</summary>
        /// <exception cref="InvalidOperationException">Not sent yet, or the item is a stream item not read yet (use <see cref="GetResultAsync"/>).</exception>
        /// <exception cref="Exceptions.ApiException{T}">The item failed; <c>ApiError</c> carries the server error.</exception>
        /// <exception cref="Exceptions.ApiException">The body could not be read, the server did not answer the item, or the connection broke.</exception>
        public T GetResult()
        {
            Item.EnsureReadSync();
            return _read();
        }

        /// <summary>Like <see cref="GetResult"/>, reading the connection up to this item when needed.</summary>
        /// <exception cref="InvalidOperationException">An earlier stream item is still open (read it to end, dispose it, or call Skip() first).</exception>
        public async Task<T> GetResultAsync(CancellationToken cancellationToken = default)
        {
            await Item.EnsureReadAsync(cancellationToken).ConfigureAwait(false);
            return _read();
        }
    }
}
