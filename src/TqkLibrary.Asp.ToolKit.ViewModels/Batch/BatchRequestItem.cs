namespace TqkLibrary.Asp.ToolKit.ViewModels.Batch
{
    /// <summary>One request inside a <see cref="BatchRequest"/>.</summary>
    public sealed class BatchRequestItem
    {
        /// <summary>Caller chosen id, unique within the batch; the response item carries the same id.</summary>
        public required string Id { get; init; }

        /// <summary>HTTP method, e.g. <c>GET</c>, <c>POST</c>.</summary>
        public required string Method { get; init; }

        /// <summary>Relative path including the query string, e.g. <c>api/users/5?expand=roles</c>.</summary>
        public required string Path { get; init; }

        /// <summary>Extra request headers; the server only applies the headers it allows.</summary>
        public Dictionary<string, string[]>? Headers { get; init; }

        /// <summary>
        /// JSON body, or null. Declared as <see cref="object"/> so this package needs no JSON library:
        /// Newtonsoft.Json reads it as a <c>JToken</c>, System.Text.Json as a <c>JsonElement</c>.
        /// </summary>
        public object? Body { get; init; }
    }
}
