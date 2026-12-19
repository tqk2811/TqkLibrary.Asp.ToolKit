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

        public static Answer Json(int status, string json) => new(status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            string boundary = MultipartMixedWriter.GetBoundary(request.Content!.Headers.ContentType!.ToString());
            Stream stream = await request.Content.ReadAsStreamAsync(cancellationToken);
            MultipartMixedReader reader = new(stream, boundary);
            List<KeyValuePair<string, HttpContent>> parts = new();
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
                parts.Add(new(item.Id, ApplicationHttpContent.CreateResponse(answer.Status, null,
                    [new("X-Request-Id", "b1:" + item.Id)], content)));
                truncate |= answer.Truncate;
            }

            MultipartContent multipart = MultipartMixedWriter.CreateContent(parts);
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
    }
}
