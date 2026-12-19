using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace TqkLibrary.Asp.ToolKit.Http.Batch.Wire
{
    /// <summary>
    /// An <c>application/http</c> part (HTTP/1.1 text: start line, headers, blank line, body). The body is copied
    /// from its <see cref="HttpContent"/> while writing (streamed, never buffered here) and flushed after each
    /// part. Disposing this disposes the body unless <c>disposeBody</c> is false.
    /// </summary>
    public sealed class ApplicationHttpContent : HttpContent
    {
        readonly string _startLine;
        readonly IReadOnlyList<KeyValuePair<string, string>> _headers;
        readonly HttpContent? _body;
        readonly bool _disposeBody;

        ApplicationHttpContent(string startLine, IEnumerable<KeyValuePair<string, string>> headers, HttpContent? body, bool disposeBody, string msgType)
        {
            _disposeBody = disposeBody;
            _startLine = startLine;
            _headers = headers.ToList();
            foreach (KeyValuePair<string, string> header in _headers)
            {
                if (header.Key.AsSpan().IndexOfAny('\r', '\n') >= 0 || header.Value.AsSpan().IndexOfAny('\r', '\n') >= 0)
                    throw new ArgumentException($"Header '{header.Key}' contains a line break.", nameof(headers));
            }
            _body = body;
            Headers.ContentType = new MediaTypeHeaderValue(BatchWireConstants.ApplicationHttp);
            Headers.ContentType.Parameters.Add(new NameValueHeaderValue("msgtype", msgType));
        }

        /// <summary>Request part: <c>METHOD /pathAndQuery HTTP/1.1</c>.</summary>
        public static ApplicationHttpContent CreateRequest(string method, string pathAndQuery, IEnumerable<KeyValuePair<string, string>> headers, HttpContent? body, bool disposeBody = true)
        {
            ArgumentException.ThrowIfNullOrEmpty(method);
            ArgumentNullException.ThrowIfNull(pathAndQuery);
            if (pathAndQuery.AsSpan().IndexOfAny(' ', '\r', '\n') >= 0)
                throw new ArgumentException("Path must not contain spaces or line breaks (escape it).", nameof(pathAndQuery));
            return new ApplicationHttpContent($"{method} /{pathAndQuery.TrimStart('/')} HTTP/1.1", headers ?? [], body, disposeBody, BatchWireConstants.MsgTypeRequest);
        }

        /// <summary>Response part: <c>HTTP/1.1 status reason</c>.</summary>
        public static ApplicationHttpContent CreateResponse(int statusCode, string? reasonPhrase, IEnumerable<KeyValuePair<string, string>> headers, HttpContent? body, bool disposeBody = true)
        {
            string reason = reasonPhrase ?? ((HttpStatusCode)statusCode).ToString();
            return new ApplicationHttpContent(
                $"HTTP/1.1 {statusCode.ToString(CultureInfo.InvariantCulture)} {reason}", headers ?? [], body, disposeBody, BatchWireConstants.MsgTypeResponse);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            StringBuilder head = new();
            head.Append(_startLine).Append("\r\n");
            foreach (KeyValuePair<string, string> header in _headers)
            {
                if (IsContentHeader(header.Key) && _body is not null) continue;
                head.Append(header.Key).Append(": ").Append(header.Value).Append("\r\n");
            }
            if (_body is not null)
            {
                foreach (KeyValuePair<string, IEnumerable<string>> header in _body.Headers.NonValidated
                    .Select(x => new KeyValuePair<string, IEnumerable<string>>(x.Key, x.Value)))
                {
                    foreach (string value in header.Value)
                        head.Append(header.Key).Append(": ").Append(value).Append("\r\n");
                }
            }
            head.Append("\r\n");
            byte[] headBytes = Encoding.UTF8.GetBytes(head.ToString());
            await stream.WriteAsync(headBytes, cancellationToken).ConfigureAwait(false);
            if (_body is not null)
                await _body.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _disposeBody) _body?.Dispose();
            base.Dispose(disposing);
        }

        static bool IsContentHeader(string name)
            => name.StartsWith("Content-", StringComparison.OrdinalIgnoreCase);
    }
}
