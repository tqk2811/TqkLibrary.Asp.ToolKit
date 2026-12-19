using System.Globalization;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>Start line and headers of an <c>application/http</c> message; the body follows in the part stream.</summary>
    public sealed class ApplicationHttpHead
    {
        internal ApplicationHttpHead(string startLine, IReadOnlyList<KeyValuePair<string, string>> headers)
        {
            StartLine = startLine;
            Headers = headers;
        }

        public string StartLine { get; }

        /// <summary>All headers, content headers included.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

        public string? GetHeader(string name)
            => Headers.Where(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).FirstOrDefault();

        /// <summary>Method and path (without leading <c>/</c>) of a request line.</summary>
        /// <exception cref="FormatException">Not a request line.</exception>
        public (string Method, string PathAndQuery) ParseRequestLine()
        {
            string[] tokens = StartLine.Split(' ');
            if (tokens.Length != 3 || !tokens[2].StartsWith("HTTP/", StringComparison.Ordinal))
                throw new FormatException($"Invalid request line '{StartLine}'.");
            return (tokens[0].ToUpperInvariant(), tokens[1].TrimStart('/'));
        }

        /// <summary>Status code and reason phrase of a status line.</summary>
        /// <exception cref="FormatException">Not a status line.</exception>
        public (int StatusCode, string? ReasonPhrase) ParseStatusLine()
        {
            string[] tokens = StartLine.Split(' ', 3);
            if (tokens.Length < 2 || !tokens[0].StartsWith("HTTP/", StringComparison.Ordinal)
                || !int.TryParse(tokens[1], NumberStyles.None, CultureInfo.InvariantCulture, out int status))
                throw new FormatException($"Invalid status line '{StartLine}'.");
            return (status, tokens.Length == 3 && tokens[2].Length > 0 ? tokens[2] : null);
        }
    }
}
