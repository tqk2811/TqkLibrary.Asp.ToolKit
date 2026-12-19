namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>One part returned by <see cref="MultipartMixedReader"/>; <see cref="Body"/> is valid until the next part is read.</summary>
    public sealed class MultipartMixedSection
    {
        internal MultipartMixedSection(IReadOnlyList<KeyValuePair<string, string>> headers, Stream body)
        {
            Headers = headers;
            Body = body;
        }

        /// <summary>Part headers.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

        /// <summary>Forward-only body stream, ends at the next boundary.</summary>
        public Stream Body { get; }

        /// <summary><c>Content-ID</c> without angle brackets, null when absent.</summary>
        public string? ContentId => GetHeader(BatchWireConstants.ContentId)?.Trim().Trim('<', '>');

        public string? ContentType => GetHeader("Content-Type");

        public string? GetHeader(string name)
            => Headers.Where(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();
    }
}
