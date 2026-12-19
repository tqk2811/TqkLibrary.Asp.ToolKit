namespace TqkLibrary.Asp.ToolKit.ViewModels.Batch
{
    /// <summary>Response of a batch call (HTTP 200 when the batch itself was valid; each item has its own status).</summary>
    public sealed class BatchResponse
    {
        /// <summary>Id of the batch request; item request ids are <c>&lt;RequestId&gt;:&lt;item id&gt;</c>.</summary>
        public string RequestId { get; init; } = string.Empty;

        /// <summary>One entry per request item, same order.</summary>
        public required List<BatchResponseItem> Items { get; init; }
    }
}
