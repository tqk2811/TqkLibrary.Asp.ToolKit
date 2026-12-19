using Microsoft.AspNetCore.Http.Features;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Body size limit of one batch item, so <c>[RequestSizeLimit]</c> and <c>[DisableRequestSizeLimit]</c> work per
    /// item. Starts at <c>TqkBatchOptions.MaxPartBodySize</c>; read-only once the item body is being read (as in Kestrel).
    /// </summary>
    public sealed class BatchItemMaxRequestBodySizeFeature : IHttpMaxRequestBodySizeFeature
    {
        long? _limit;

        public BatchItemMaxRequestBodySizeFeature(long? limit) => _limit = limit;

        public bool IsReadOnly { get; private set; }

        /// <exception cref="InvalidOperationException">Set after the body started being read.</exception>
        public long? MaxRequestBodySize
        {
            get => _limit;
            set
            {
                if (IsReadOnly) throw new InvalidOperationException("The maximum request body size cannot be modified after the batch item body has been read.");
                _limit = value;
            }
        }

        internal void MarkReading() => IsReadOnly = true;
    }
}
