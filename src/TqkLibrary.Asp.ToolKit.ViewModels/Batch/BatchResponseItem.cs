namespace TqkLibrary.Asp.ToolKit.ViewModels.Batch
{
    /// <summary>Result of one <see cref="BatchRequestItem"/>.</summary>
    public sealed class BatchResponseItem
    {
        /// <summary>Id of the request item.</summary>
        public required string Id { get; init; }

        /// <summary>HTTP status code the item would have returned as a single call.</summary>
        public int Status { get; init; }

        /// <summary>Response headers the server chose to forward, or null.</summary>
        public Dictionary<string, string[]>? Headers { get; init; }

        /// <summary>
        /// Same envelope as a single call: <see cref="ApiResponse{T}"/> on success, <see cref="ApiErrorResponse"/> on
        /// error, null when there is no body (e.g. 204). See <see cref="BatchRequestItem.Body"/> for the runtime type.
        /// </summary>
        public object? Body { get; init; }
    }
}
