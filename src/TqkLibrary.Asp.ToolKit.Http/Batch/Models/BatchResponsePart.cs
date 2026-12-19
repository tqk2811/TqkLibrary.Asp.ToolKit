namespace TqkLibrary.Asp.ToolKit.Http.Batch.Models
{
    /// <summary>Response of one batch item, body buffered (batch items are JSON).</summary>
    public sealed class BatchResponsePart
    {
        /// <summary>Id of the request part (from <c>Content-ID</c>).</summary>
        public required string Id { get; init; }

        public required int StatusCode { get; init; }

        public string? ReasonPhrase { get; init; }

        /// <summary>Response headers except <c>Content-Type</c>/<c>Content-Length</c>.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

        /// <summary>Body bytes (the usual ApiResponse / ApiErrorResponse JSON), null when empty.</summary>
        public byte[]? Body { get; init; }

        public string? ContentType { get; init; }

        /// <summary>First value of a header, case-insensitive; null when absent.</summary>
        public string? GetHeader(string name)
            => Headers.Where(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();
    }
}
