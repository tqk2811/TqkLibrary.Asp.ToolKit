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

        /// <summary>Throws when the item failed (same exceptions as <see cref="BatchResultHandle{T}.GetResult"/>).</summary>
        public void GetResult() => _read();
    }
}
