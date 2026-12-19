namespace TqkLibrary.Asp.ToolKit.Http.Batch
{
    /// <summary>Result of a batch item without data.</summary>
    public sealed class BatchVoidResultHandle
    {
        readonly Action _read;

        internal BatchVoidResultHandle(BatchItemHandle item, Action read)
        {
            Item = item;
            _read = read;
        }

        /// <summary>The untyped item (id, raw response).</summary>
        public BatchItemHandle Item { get; }

        /// <summary>Discards the item without reading it; see <see cref="BatchItemHandle.Skip"/>.</summary>
        public void Skip() => Item.Skip();

        /// <summary>Throws when the item failed (same rules as <see cref="BatchResultHandle{T}.GetResult"/>).</summary>
        public void GetResult()
        {
            Item.EnsureReadSync();
            _read();
        }

        /// <summary>Async variant (same rules as <see cref="BatchResultHandle{T}.GetResultAsync"/>).</summary>
        public async Task GetResultAsync(CancellationToken cancellationToken = default)
        {
            await Item.EnsureReadAsync(cancellationToken).ConfigureAwait(false);
            _read();
        }
    }
}
