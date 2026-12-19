using System.Net.Http.Headers;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>Builds the <c>multipart/mixed</c> body of a batch request or response; parts keep their order.</summary>
    public static class MultipartMixedWriter
    {
        /// <param name="parts">Item id and its part (usually an <see cref="ApplicationHttpContent"/>), in order.</param>
        /// <param name="boundary">Boundary; null generates one.</param>
        public static MultipartContent CreateContent(IEnumerable<KeyValuePair<string, HttpContent>> parts, string? boundary = null)
        {
            ArgumentNullException.ThrowIfNull(parts);
            MultipartContent content = boundary is null ? new MultipartContent("mixed") : new MultipartContent("mixed", boundary);
            foreach (KeyValuePair<string, HttpContent> part in parts)
            {
                part.Value.Headers.Remove(BatchWireConstants.ContentId);
                part.Value.Headers.TryAddWithoutValidation(BatchWireConstants.ContentId, "<" + part.Key + ">");
                content.Add(part.Value);
            }
            return content;
        }

        /// <summary>Boundary parameter of a <c>multipart/mixed</c> content type.</summary>
        /// <exception cref="FormatException">Not multipart/mixed or no boundary.</exception>
        public static string GetBoundary(string? contentType)
        {
            if (contentType is null || !MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? mediaType)
                || !string.Equals(mediaType.MediaType, BatchWireConstants.MultipartMixed, StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"Expected '{BatchWireConstants.MultipartMixed}' content, got '{contentType}'.");
            string? boundary = mediaType.Parameters
                .FirstOrDefault(x => string.Equals(x.Name, "boundary", StringComparison.OrdinalIgnoreCase))?.Value?.Trim('"');
            if (string.IsNullOrEmpty(boundary)) throw new FormatException("multipart/mixed content has no boundary.");
            return boundary;
        }
    }
}
