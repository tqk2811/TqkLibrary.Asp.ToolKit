using System.Net;
using System.Text;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Extensions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests
{
    public class BatchTests
    {
        static RequestBuilder Get(TestApp app, string path) => app.Api.CreateRequest().WithUrlGet(path);

        static string ErrorCode(Action read)
            => Assert.Throws<ApiException<ApiErrorResponse>>(read).ApiError!.Code;

        static async Task<string> ErrorCodeAsync(Func<Task> read)
            => (await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(read)).ApiError!.Code;

        /// <summary>Posts raw <c>application/http</c> heads as one batch; returns each item's status and body, in item order.</summary>
        internal static async Task<List<(int Status, string Body, ApplicationHttpHead Head)>> SendRawAsync(TestApp app, params string[] heads)
            => (await SendRawWireAsync(app, heads)).OrderBy(x => int.Parse(x.Id)).Select(x => (x.Status, x.Body, x.Head)).ToList();

        /// <summary>Like <see cref="SendRawAsync"/>, in response wire order with the part ids.</summary>
        internal static async Task<List<(string Id, int Status, string Body, ApplicationHttpHead Head)>> SendRawWireAsync(TestApp app, params string[] heads)
        {
            using HttpResponseMessage response = await app.Api.CreateRequest().WithUrlPost("api/$batch", RawContent(heads)).WithCheckStatusCode(false).ExecuteAsync();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            MultipartMixedReader reader = new(await response.Content.ReadAsStreamAsync(), MultipartMixedWriter.GetBoundary(response.Content.Headers.ContentType!.ToString()));
            List<(string, int, string, ApplicationHttpHead)> items = new();
            while (await reader.ReadNextSectionAsync() is MultipartMixedSection section)
            {
                ApplicationHttpHead head = await ApplicationHttpReader.ReadHeadAsync(section.Body);
                using StreamReader body = new(section.Body);
                items.Add((section.ContentId!, head.ParseStatusLine().StatusCode, await body.ReadToEndAsync(), head));
            }
            return items;
        }

        /// <summary>Batch body with one part per raw <c>application/http</c> request, Content-IDs 1, 2, ...</summary>
        internal static ByteArrayContent RawContent(params string[] heads)
        {
            StringBuilder wire = new();
            for (int i = 0; i < heads.Length; i++)
                wire.Append("--b1\r\nContent-Type: application/http; msgtype=request\r\nContent-ID: <").Append(i + 1).Append(">\r\n\r\n").Append(heads[i]).Append("\r\n");
            wire.Append("--b1--\r\n");
            ByteArrayContent content = new(Encoding.ASCII.GetBytes(wire.ToString()));
            content.Headers.TryAddWithoutValidation("Content-Type", "multipart/mixed; boundary=b1");
            return content;
        }

        [Fact]
        public async Task UnsafeTargets_Rejected()
        {
            await using TestApp app = await TestApp.StartAsync();
            string[] targets =
            {
                "/api/../health", "/api/./products/1", "/api/%2e%2e/health", "/api/products%2F1", "/api%5Cproducts/1",
                "/api\\products/1", "//api/products/1", "http://evil/api/products/1",
            };
            var items = await SendRawAsync(app, targets.Select(x => $"GET {x} HTTP/1.1\r\n\r\n").ToArray());
            Assert.All(items, x => Assert.Equal(400, x.Status));
            Assert.All(items, x => Assert.Contains(ApiErrorCodes.ValidationFailed, x.Body));
        }

        [Fact]
        public async Task PathPrefix_MatchesOnSegmentBoundary()
        {
            await using TestApp app = await TestApp.StartAsync(o =>
            {
                o.AllowedPathPrefixes.Clear();
                o.AllowedPathPrefixes.Add("/api/products");
            });
            var items = await SendRawAsync(app,
                "GET /api/products-admin HTTP/1.1\r\n\r\n", "GET /api/products/1 HTTP/1.1\r\n\r\n");
            Assert.Equal(403, items[0].Status);
            Assert.Contains(ApiErrorCodes.BatchPathNotAllowed, items[0].Body);
            Assert.Equal(200, items[1].Status);
        }

        [Fact]
        public async Task PartIdentityHeaders_Rejected()
        {
            await using TestApp app = await TestApp.StartAsync();
            var items = await SendRawAsync(app,
                "GET /api/products/secret HTTP/1.1\r\nAuthorization: Bearer good\r\n\r\n",
                "GET /api/products/1 HTTP/1.1\r\nCookie: a=1\r\n\r\n");
            Assert.All(items, x => Assert.Equal(400, x.Status));
            Assert.All(items, x => Assert.Contains("identity of the batch request", x.Body));
        }

        [Fact]
        public async Task IdentityHeaders_InheritedEvenWhenRemovedFromOptions()
        {
            await using TestApp app = await TestApp.StartAsync(o => o.InheritedHeaders.Clear());
            app.Api.SetBearerToken("good");
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<string> allowed = batch.Add(Get(app, "api/products/secret")).As<string>();
            await using (await batch.SendAsync())
                Assert.Equal("alice", allowed.GetResult());
        }

        [Fact]
        public async Task PartHopByHopAndHostHeaders_Ignored()
        {
            await using TestApp app = await TestApp.StartAsync(null, typeof(EchoController));
            var items = await SendRawAsync(app,
                "GET /api/echo/headers HTTP/1.1\r\nHost: evil\r\nConnection: close\r\nExpect: 100-continue\r\nUpgrade: websocket\r\nProxy-Authorization: x\r\nX-Part: 1\r\n\r\n");
            Assert.Equal(200, items[0].Status);
            Assert.Contains("Host=localhost;Connection=;Expect=;Upgrade=;Proxy-Authorization=;Accept-Language=;X-Part=1", items[0].Body);
        }

        [Fact]
        public async Task RequestSizeLimit_AppliesPerItem()
        {
            await using TestApp app = await TestApp.StartAsync(null, typeof(EchoController));
            var items = await SendRawAsync(app,
                "POST /api/echo/small HTTP/1.1\r\nContent-Type: text/plain\r\n\r\n" + new string('x', 100),
                "POST /api/echo/small HTTP/1.1\r\nContent-Type: text/plain\r\n\r\nabc");
            Assert.Equal(413, items[0].Status);
            Assert.Contains(ApiErrorCodes.BatchTooLarge, items[0].Body);
            Assert.Equal(200, items[1].Status);
        }

        [Fact]
        public async Task SynchronousRead_WhenItemAllowsIt()
        {
            await using TestApp app = await TestApp.StartAsync(null, typeof(EchoController));
            var items = await SendRawAsync(app, "POST /api/echo/sync HTTP/1.1\r\nContent-Type: text/plain\r\n\r\nhello");
            Assert.Equal(200, items[0].Status);
            Assert.Contains("hello", items[0].Body);
        }

        [Fact]
        public async Task ResponsePartHeads_HaveNoContentLength()
        {
            await using TestApp app = await TestApp.StartAsync(null, typeof(EchoController));
            var items = await SendRawAsync(app, "GET /api/echo/wrong-length HTTP/1.1\r\n\r\n", "GET /health HTTP/1.1\r\n\r\n");
            Assert.Equal("abcd", items[0].Body);
            Assert.Equal(403, items[1].Status);
            Assert.All(items, x => Assert.Null(x.Head.GetHeader("Content-Length")));
        }

        [Fact]
        public async Task JsonItems_SuccessValidationAndNotFound()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<ProductDto> ok = batch.Add(Get(app, "api/products/1")).As<ProductDto>();
            BatchResultHandle<ProductDto> invalid = batch.Add(app.Api.CreateRequest().WithUrlPostJson("api/products", new { })).As<ProductDto>();
            BatchResultHandle<ProductDto> created = batch.Add(app.Api.CreateRequest().WithUrlPostJson("api/products", new { Name = "c" })).As<ProductDto>();
            BatchResultHandle<ProductDto> missing = batch.Add(Get(app, "api/products/404")).As<ProductDto>();
            BatchResultHandle<string> unmatched = batch.Add(Get(app, "api/nothing-here")).As<string>();
            BatchVoidResultHandle deleted = batch.Add(app.Api.CreateRequest().WithUrl("api/products/3", HttpMethod.Delete)).AsVoid();
            BatchResultHandle<string> search = batch.Add(Get(app, "api/products/search?name=x").WithHeader("X-Tenant", "t")).As<string>();

            await using BatchResult result = await batch.SendAsync();
            Assert.Equal("p1", ok.GetResult().Name);
            Assert.Equal(ApiErrorCodes.ValidationFailed, ErrorCode(() => invalid.GetResult()));
            Assert.Equal("c", created.GetResult().Name);
            Assert.Equal(201, created.Item.Response!.StatusCode);
            Assert.Equal(ApiErrorCodes.NotFound, ErrorCode(() => missing.GetResult()));
            Assert.Equal(HttpStatusCode.NotFound, Assert.ThrowsAny<ApiException>(() => unmatched.GetResult()).StatusCode);
            deleted.GetResult();
            Assert.Equal(204, deleted.Item.Response!.StatusCode);
            Assert.Equal("x@t", search.GetResult());
        }

        [Fact]
        public async Task ItemRequestId_IsBatchIdAndItemId()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<string> id = batch.Add(Get(app, "api/products/request-id"), "a1").As<string>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(result.RequestId + ":a1", id.GetResult());
            Assert.Equal(result.RequestId + ":a1", id.Item.Response!.GetHeader("X-Request-Id"));
        }

        [Fact]
        public async Task Auth_RunsPerItemFromInheritedHeader()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder anonymous = app.Api.Batch();
            BatchResultHandle<string> denied = anonymous.Add(Get(app, "api/products/secret")).As<string>();
            await using (await anonymous.SendAsync())
                Assert.Equal(HttpStatusCode.Unauthorized, Assert.ThrowsAny<ApiException>(() => denied.GetResult()).StatusCode);

            app.Api.SetBearerToken("good");
            BatchBuilder signedIn = app.Api.Batch();
            BatchResultHandle<string> allowed = signedIn.Add(Get(app, "api/products/secret")).As<string>();
            await using (await signedIn.SendAsync())
                Assert.Equal("alice", allowed.GetResult());
        }

        [Fact]
        public async Task StopOnError_RemainingItemsSkipped()
        {
            // One at a time, so the failure is known before the next item would start.
            await using TestApp app = await TestApp.StartAsync(o => o.MaxConcurrency = 1);
            BatchBuilder batch = app.Api.Batch();
            batch.ContinueOnError = false;
            BatchResultHandle<ProductDto> first = batch.Add(Get(app, "api/products/1")).As<ProductDto>();
            BatchResultHandle<ProductDto> failed = batch.Add(Get(app, "api/products/404")).As<ProductDto>();
            BatchResultHandle<ProductDto> skipped = batch.Add(Get(app, "api/products/2")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(1, first.GetResult().Id);
            Assert.Equal(ApiErrorCodes.NotFound, ErrorCode(() => failed.GetResult()));
            Assert.Equal(ApiErrorCodes.BatchItemSkipped, ErrorCode(() => skipped.GetResult()));
            Assert.Equal(424, skipped.Item.Response!.StatusCode);
        }

        [Fact]
        public async Task MaxItemsExceeded_ExtraItemsRejected()
        {
            await using TestApp app = await TestApp.StartAsync(o => o.MaxItems = 2);
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<ProductDto>[] items = Enumerable.Range(1, 3).Select(i => batch.Add(Get(app, "api/products/" + i)).As<ProductDto>()).ToArray();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(2, items[1].GetResult().Id);
            Assert.Equal(ApiErrorCodes.BatchTooLarge, ErrorCode(() => items[2].GetResult()));
            Assert.Equal(413, items[2].Item.Response!.StatusCode);
        }

        [Fact]
        public async Task NestedBatchAndForeignPath_Rejected()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<string> nested = batch.Add(app.Api.CreateRequest().WithUrlPost("api/$batch", new StringContent("x"))).As<string>();
            BatchResultHandle<string> foreign = batch.Add(Get(app, "health")).As<string>();
            BatchResultHandle<ProductDto> ok = batch.Add(Get(app, "api/products/9")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(ApiErrorCodes.BatchNestedNotAllowed, await ErrorCodeAsync(() => nested.GetResultAsync()));
            Assert.Equal(ApiErrorCodes.BatchPathNotAllowed, ErrorCode(() => foreign.GetResult()));
            Assert.Equal(9, ok.GetResult().Id);
        }

        [Fact]
        public async Task NotMultipart_BatchLevelError()
        {
            await using TestApp app = await TestApp.StartAsync();
            using HttpResponseMessage response = await app.Api.CreateRequest().WithUrlPostJson("api/$batch", new { }).WithCheckStatusCode(false).ExecuteAsync();
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
            Assert.Contains(ApiErrorCodes.ValidationFailed, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task EachItem_HasOwnDiScope()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<int> a = batch.Add(Get(app, "api/products/scope")).As<int>();
            BatchResultHandle<int> b = batch.Add(Get(app, "api/products/scope")).As<int>();
            await using BatchResult result = await batch.SendAsync();
            Assert.NotEqual(a.GetResult(), b.GetResult());
        }

        [Fact]
        public async Task UploadAndDownloadStreams()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<long> upload = batch.Add(app.Api.CreateRequest()
                .WithUrlPost("api/files/upload", new StreamContent(new MemoryStream(new byte[300_000])))).As<long>();
            BatchStreamHandle download = batch.Add(Get(app, "api/files/download?size=500000&gated=false")).AsStream();
            BatchResultHandle<ProductDto> json = batch.Add(Get(app, "api/products/1")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(1, json.GetResult().Id);
            Assert.Equal(300_000, await upload.GetResultAsync());
            await using Stream stream = await download.OpenAsync();
            MemoryStream copy = new();
            await stream.CopyToAsync(copy);
            Assert.Equal(500_000, copy.Length);
        }

        [Fact]
        public async Task Download_IsStreamedNotBuffered()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchStreamHandle download = batch.Add(Get(app, "api/files/download?size=2000000&gated=true")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            await using Stream stream = await download.OpenAsync();
            // The server holds the rest until the first chunk reached us: a buffered response would never arrive.
            // The client reader holds back a few bytes that could start the next boundary, so do not ask for the whole chunk.
            byte[] buffer = new byte[GeneratedStream.FirstChunk - 1024];
            await stream.ReadExactlyAsync(buffer);
            app.Services.GetRequiredService<DownloadGate>().Release();
            MemoryStream rest = new();
            await stream.CopyToAsync(rest);
            Assert.Equal(2_000_000 - buffer.Length, rest.Length);
        }

        [Fact]
        public async Task MidStreamFailure_FaultsItemAndLaterOnes()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            BatchResultHandle<ProductDto> json = batch.Add(Get(app, "api/products/1")).As<ProductDto>();
            BatchStreamHandle broken = batch.Add(Get(app, "api/files/broken")).AsStream();
            BatchStreamHandle after = batch.Add(Get(app, "api/files/download?size=10&gated=false")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(1, json.GetResult().Id);
            await Assert.ThrowsAnyAsync<Exception>(async () =>
            {
                await using Stream stream = await broken.OpenAsync();
                await stream.CopyToAsync(Stream.Null);
            });
            await Assert.ThrowsAnyAsync<ApiException>(() => after.OpenAsync());
        }

        [Fact]
        public async Task SkipBeforeReached_DrainsAtMostMaxDrainBytes()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            batch.MaxDrainBytes = 64 * 1024;
            BatchStreamHandle skipped = batch.Add(Get(app, "api/files/download?size=2000000&gated=false")).AsStream();
            BatchStreamHandle after = batch.Add(Get(app, "api/files/download?size=10&gated=false")).AsStream();
            skipped.Skip();
            await using BatchResult result = await batch.SendAsync();
            await Assert.ThrowsAnyAsync<ApiException>(() => after.OpenAsync());
        }

        [Fact]
        public async Task SkipOfCurrentStream_DrainsAtMostMaxDrainBytes()
        {
            await using TestApp app = await TestApp.StartAsync();
            BatchBuilder batch = app.Api.Batch();
            batch.MaxDrainBytes = 64 * 1024;
            BatchStreamHandle skipped = batch.Add(Get(app, "api/files/download?size=2000000&gated=false")).AsStream();
            BatchStreamHandle after = batch.Add(Get(app, "api/files/download?size=10&gated=false")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            // Reaches the first download (now in front, unread), then refuses to pass it.
            await Assert.ThrowsAsync<InvalidOperationException>(() => after.OpenAsync());
            skipped.Skip();
            await Assert.ThrowsAnyAsync<ApiException>(() => after.OpenAsync());
        }
    }
}
