using System.Text;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>Reads the head of an <c>application/http</c> message from a part stream, leaving the body unread.</summary>
    public static class ApplicationHttpReader
    {
        /// <summary>Most bytes of a head (start line and headers).</summary>
        public const int MaxHeadLength = 64 * 1024;

        /// <summary>Most header lines of a head.</summary>
        public const int MaxHeaderCount = 100;

        /// <exception cref="FormatException">No complete head, longer than 64 KiB or more than 100 headers.</exception>
        public static async Task<ApplicationHttpHead> ReadHeadAsync(Stream stream, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(stream);
            // Byte by byte so nothing of the body is consumed; heads are small, and a MultipartMixedReader part
            // stream is buffered and resumes its delimiter search, so this stays linear in the head size.
            List<byte> head = new(512);
            byte[] one = new byte[1];
            while (true)
            {
                int read = await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    // A head without a body may end without the blank line.
                    if (head.Count == 0) throw new FormatException("Empty application/http message.");
                    break;
                }
                head.Add(one[0]);
                int n = head.Count;
                if (n >= 4 && head[n - 4] == '\r' && head[n - 3] == '\n' && head[n - 2] == '\r' && head[n - 1] == '\n')
                {
                    head.RemoveRange(n - 4, 4);
                    break;
                }
                if (n > MaxHeadLength) throw new FormatException("application/http head is too long.");
            }

            string[] lines = Encoding.UTF8.GetString(head.ToArray()).Split("\r\n");
            List<KeyValuePair<string, string>> headers = new();
            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) throw new FormatException($"Invalid header line '{lines[i]}'.");
                if (headers.Count >= MaxHeaderCount) throw new FormatException("application/http head has too many headers.");
                headers.Add(new(lines[i].Substring(0, colon).Trim(), lines[i].Substring(colon + 1).Trim()));
            }
            return new ApplicationHttpHead(lines[0], headers);
        }
    }
}
