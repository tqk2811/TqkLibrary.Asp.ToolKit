using System.Net;
using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    /// <summary>Fake batch endpoint: parses the multipart/mixed request with the library reader and answers each part.</summary>
    sealed class BatchServerHandler : HttpMessageHandler
    {
        public sealed record ReceivedItem(string Id, string Method, string Path, IReadOnlyList<KeyValuePair<string, string>> Headers, byte[] Body);

        public sealed record Answer(int Status, string? ContentType, byte[]? Body, bool Truncate = false);

        readonly Func<ReceivedItem, Answer> _answer;

        public BatchServerHandler(Func<ReceivedItem, Answer> answer) => _answer = answer;

        public List<ReceivedItem> Received { get; } = new();

        public HttpRequestMessage? Request { get; private set; }

        /// <summary>When set, only the first N parts are answered.</summary>
        public int? AnswerOnly { get; set; }

        /// <summary>Like the real server: parts without a stream body first, then octet-stream parts, each in request order.</summary>
        public bool JsonFirst { get; set; }

        /// <summary>Content-ID written for a received id (default: the same id).</summary>
        public Func<string, string> ResponseId { get; set; } = id => id;

        /// <summary>When set, the response stops after this many parts (and the next delimiter line) until <see cref="ReleaseRest"/>.</summary>
        public int? HoldAfterParts { get; set; }

        readonly TaskCompletionSource _rest = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void ReleaseRest() => _rest.TrySetResult();

        public static Answer Json(int status, string json) => new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            string boundary = MultipartMixedWriter.GetBoundary(request.Content!.Headers.ContentType!.ToString());
            Stream stream = await request.Content.ReadAsStreamAsync(cancellationToken);
            MultipartMixedReader reader = new(stream, boundary);
            List<(KeyValuePair<string, HttpContent> Part, bool Stream)> parts = new();
            bool truncate = false;
            while (await reader.ReadNextSectionAsync(cancellationToken) is MultipartMixedSection section)
            {
                ApplicationHttpHead head = await ApplicationHttpReader.ReadHeadAsync(section.Body, cancellationToken);
                (string method, string path) = head.ParseRequestLine();
                using MemoryStream body = new();
                await section.Body.CopyToAsync(body, cancellationToken);
                ReceivedItem item = new(section.ContentId!, method, path, head.Headers, body.ToArray());
                Received.Add(item);
                if (AnswerOnly is int only && parts.Count >= only) continue;
                Answer answer = _answer(item);
                ByteArrayContent? content = null;
                if (answer.Body is not null)
                {
                    content = new ByteArrayContent(answer.Body);
                    if (answer.ContentType is not null) content.Headers.TryAddWithoutValidation("Content-Type", answer.ContentType);
                }
                parts.Add((new(ResponseId(item.Id), ApplicationHttpContent.CreateResponse(answer.Status, null,
                    [new("X-Request-Id", "b1:" + item.Id)], content)), answer.ContentType == "application/octet-stream"));
                truncate |= answer.Truncate;
            }

            IEnumerable<(KeyValuePair<string, HttpContent> Part, bool Stream)> ordered = JsonFirst ? parts.Where(x => !x.Stream).Concat(parts.Where(x => x.Stream)) : parts;
            MultipartContent multipart = MultipartMixedWriter.CreateContent(ordered.Select(x => x.Part));
            if (HoldAfterParts is int hold)
            {
                byte[] bytes = await multipart.ReadAsByteArrayAsync(cancellationToken);
                string responseBoundary = MultipartMixedWriter.GetBoundary(multipart.Headers.ContentType!.ToString());
                byte[] marker = Encoding.ASCII.GetBytes("\r\n--" + responseBoundary);
                int split = 0;
                for (int i = 0; i < hold; i++) split = bytes.AsSpan(split + 1).IndexOf(marker) + split + 1;
                // Hold after the delimiter line, inside the next part head: the previous body can end, the next head cannot.
                if (hold > 0) split += marker.Length + 2;
                HttpResponseMessage held = new(HttpStatusCode.OK) { RequestMessage = request };
                held.Content = new StreamContent(new HeldStream(bytes, split, _rest.Task));
                held.Content.Headers.ContentType = multipart.Headers.ContentType;
                return held;
            }
            HttpResponseMessage response = new(HttpStatusCode.OK) { RequestMessage = request };
            response.Headers.Add("X-Request-Id", "b1");
            if (!truncate)
            {
                response.Content = multipart;
                return response;
            }
            // Simulate a connection dropped in the middle of the last part.
            byte[] all = await multipart.ReadAsByteArrayAsync(cancellationToken);
            ByteArrayContent cut = new(all, 0, all.Length - 1000);
            cut.Headers.ContentType = multipart.Headers.ContentType;
            response.Content = cut;
            return response;
        }

        /// <summary>Returns the bytes before <c>split</c>, then waits for the release before the rest.</summary>
        sealed class HeldStream(byte[] bytes, int split, Task release) : Stream
        {
            int _position;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_position == split) await release.WaitAsync(cancellationToken);
                int end = _position < split ? split : bytes.Length;
                int count = Math.Min(buffer.Length, end - _position);
                bytes.AsMemory(_position, count).CopyTo(buffer);
                _position += count;
                return count;
            }

            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
