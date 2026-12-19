using System.Net;
using System.Text;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    /// <summary>Answers every request with a fixed response and records what was sent.</summary>
    sealed class FakeHandler : HttpMessageHandler
    {
        readonly HttpStatusCode _status;
        readonly string _body;
        readonly string? _requestIdHeader;

        public FakeHandler(HttpStatusCode status, string body, string? requestIdHeader = null)
        {
            _status = status;
            _body = body;
            _requestIdHeader = requestIdHeader;
        }

        public List<(HttpMethod Method, Uri? Uri, string? Body)> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri, body));
            HttpResponseMessage response = new(_status)
            {
                RequestMessage = request,
                Content = new StringContent(_body, Encoding.UTF8, _body.StartsWith('{') ? "application/json" : "text/plain"),
            };
            if (_requestIdHeader is not null) response.Headers.Add("X-Request-Id", _requestIdHeader);
            return response;
        }
    }
}
