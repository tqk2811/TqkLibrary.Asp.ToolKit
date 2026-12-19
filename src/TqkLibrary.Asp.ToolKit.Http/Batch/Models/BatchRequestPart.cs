namespace TqkLibrary.Asp.ToolKit.Http.Batch.Models
{
    /// <summary>One request inside a <c>multipart/mixed</c> batch (an <c>application/http</c> part).</summary>
    public sealed class BatchRequestPart
    {
        /// <summary>Part id, sent as <c>Content-ID: &lt;id&gt;</c>; unique in the batch.</summary>
        public required string Id { get; init; }

        /// <summary>HTTP method, e.g. <c>GET</c>.</summary>
        public required string Method { get; init; }

        /// <summary>Path relative to the API base address, query included, without a leading <c>/</c>.</summary>
        public required string PathAndQuery { get; init; }

        /// <summary>Request headers (content headers live in <see cref="Content"/>).</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; init; } = [];

        /// <summary>Body with its content headers, null when there is no body. Written once when sent.</summary>
        public HttpContent? Content { get; init; }

        /// <summary>Whether sending the batch disposes <see cref="Content"/>.</summary>
        public bool DisposeContent { get; init; } = true;

        /// <summary>True when <see cref="Content"/> is streamed (not JSON and not a buffered <see cref="ByteArrayContent"/> such as form-urlencoded or string): a stream upload item.</summary>
        public bool IsStreamBody { get; init; }
    }
}
