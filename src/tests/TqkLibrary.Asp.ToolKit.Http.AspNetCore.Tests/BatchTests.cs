using System.Net;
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
            await using TestApp app = await TestApp.StartAsync();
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
    }
}
