namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>Download result of a stream batch item.</summary>
    public sealed class BatchStreamHandle
    {
        internal BatchStreamHandle(BatchItemHandle item) => Item = item;

        /// <summary>The untyped item (id, status, headers such as Content-Type).</summary>
        public BatchItemHandle Item { get; }

        /// <summary>Discards the item without reading it; see <see cref="BatchItemHandle.Skip"/>.</summary>
        public void Skip() => Item.Skip();

        /// <summary>
        /// Opens the body, bound to the batch connection: read it to end, dispose it (discarding the rest) or call <see cref="Skip"/> before
        /// reading later items. Can be opened once.
        /// </summary>
        /// <exception cref="InvalidOperationException">An earlier stream item is still open, or this stream was already opened.</exception>
        /// <exception cref="Exceptions.ApiException{T}">The item failed (error status); <c>ApiError</c> carries the server error.</exception>
        public async Task<Stream> OpenAsync(CancellationToken cancellationToken = default)
        {
            await Item.EnsureReadAsync(cancellationToken).ConfigureAwait(false);
            return Item.TakeStream();
        }
    }
}
