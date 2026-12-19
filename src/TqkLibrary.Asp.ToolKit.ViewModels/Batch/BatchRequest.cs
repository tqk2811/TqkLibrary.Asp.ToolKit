namespace TqkLibrary.Asp.ToolKit.ViewModels.Batch
{
    /// <summary>Body of a batch call: several API requests sent in one HTTP request, each answered separately.</summary>
    public sealed class BatchRequest
    {
        /// <summary>Requests to run, in order.</summary>
        public required List<BatchRequestItem> Items { get; init; }

        /// <summary>
        /// Whether the server keeps running items after one fails; null means the server default (true).
        /// When false, items after the first failure are answered with <see cref="ApiErrorCodes.BatchItemSkipped"/>.
        /// </summary>
        public bool? ContinueOnError { get; init; }
    }
}
