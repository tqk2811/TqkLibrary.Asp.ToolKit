using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using System.Globalization;
using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch
{
    /// <summary>
    /// Writes the <c>multipart/mixed</c> batch response straight to the outer response: each part head when its item
    /// starts, then its body as it is written, flushed. Nothing is buffered.
    /// </summary>
    public sealed class BatchResponseWriter
    {
        readonly HttpContext _context;
        readonly string _boundary;
        bool _started;
        int _parts;

        public BatchResponseWriter(HttpContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _boundary = "batch_" + Guid.NewGuid().ToString("N");
        }

        /// <summary>True once the outer response headers were sent.</summary>
        public bool HasStarted => _started;

        async Task EnsureStartedAsync(CancellationToken cancellationToken)
        {
            if (_started) return;
            _started = true;
            HttpResponse response = _context.Response;
            response.StatusCode = StatusCodes.Status200OK;
            response.ContentType = BatchWireConstants.MultipartMixed + "; boundary=" + _boundary;
            response.Headers.CacheControl = "no-cache";
            // Compression middlewares (ResponseCompression, nginx) skip a response that already has an encoding,
            // and buffering proxies honor X-Accel-Buffering: a compressed or buffered batch would stall streamed items.
            response.Headers.ContentEncoding = "identity";
            response.Headers["X-Accel-Buffering"] = "no";
            _context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            await response.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Writes the part delimiter, part headers and the <c>application/http</c> status line and headers
        /// (<c>Content-Length</c> and <c>Transfer-Encoding</c> are left out: the boundary frames the body).
        /// </summary>
        public async Task WritePartHeadAsync(string id, int statusCode, string? reasonPhrase, IHeaderDictionary headers, CancellationToken cancellationToken)
        {
            await EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
            string reason = string.IsNullOrEmpty(reasonPhrase) ? ReasonPhrases.GetReasonPhrase(statusCode) : reasonPhrase;
            if (string.IsNullOrEmpty(reason)) reason = "Unknown";
            StringBuilder head = new();
            if (_parts > 0) head.Append("\r\n");
            head.Append("--").Append(_boundary).Append("\r\n");
            head.Append("Content-Type: ").Append(BatchWireConstants.ApplicationHttp).Append("; msgtype=").Append(BatchWireConstants.MsgTypeResponse).Append("\r\n");
            head.Append(BatchWireConstants.ContentId).Append(": <").Append(id).Append(">\r\n\r\n");
            head.Append("HTTP/1.1 ").Append(statusCode.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(reason).Append("\r\n");
            foreach (KeyValuePair<string, StringValues> header in headers)
            {
                // Parts are framed by the boundary: a Content-Length here could disagree with the bytes actually written.
                if (string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (string? value in header.Value)
                {
                    if (value is null || value.AsSpan().IndexOfAny('\r', '\n') >= 0) continue;
                    head.Append(header.Key).Append(": ").Append(value).Append("\r\n");
                }
            }
            head.Append("\r\n");
            _parts++;
            await WriteRawAsync(Encoding.UTF8.GetBytes(head.ToString()), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Writes body bytes of the current part and flushes them.</summary>
        public Task WriteBodyAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
            => WriteRawAsync(data, cancellationToken);

        public Task FlushAsync(CancellationToken cancellationToken)
            => _context.Response.Body.FlushAsync(cancellationToken);

        /// <summary>Writes a whole part with a JSON body.</summary>
        public async Task WriteJsonPartAsync(string id, int statusCode, string requestIdHeader, string requestId, string json, CancellationToken cancellationToken)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            HeaderDictionary headers = new()
            {
                [requestIdHeader] = requestId,
                ["Content-Type"] = "application/json; charset=utf-8",
            };
            await WritePartHeadAsync(id, statusCode, null, headers, cancellationToken).ConfigureAwait(false);
            await WriteRawAsync(body, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Writes the close delimiter.</summary>
        public async Task CompleteAsync(CancellationToken cancellationToken)
        {
            await EnsureStartedAsync(cancellationToken).ConfigureAwait(false);
            await WriteRawAsync(Encoding.ASCII.GetBytes((_parts > 0 ? "\r\n" : string.Empty) + "--" + _boundary + "--\r\n"), cancellationToken).ConfigureAwait(false);
        }

        async Task WriteRawAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            Stream body = _context.Response.Body;
            await body.WriteAsync(data, cancellationToken).ConfigureAwait(false);
            await body.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
