using System.Net;
using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class BatchBuilderTests
    {
        static BatchServerHandler.Answer Route(BatchServerHandler.ReceivedItem item) => item.Path switch
        {
            "api/products/1" => BatchServerHandler.Json(200, """{"requestId":"b1:1","data":{"name":"a"}}"""),
            "api/products/2" => BatchServerHandler.Json(404, """{"requestId":"b1:2","error":{"code":"NOT_FOUND","message":"missing"}}"""),
            "api/products/3" => new(204, null, null),
            "api/ids" => BatchServerHandler.Json(200, """{"requestId":"r","data":[1,2],"meta":{"page":1,"pageSize":2,"total":5,"totalPages":3}}"""),
            "api/file" => new(200, "application/octet-stream", Encoding.ASCII.GetBytes(new string('f', 100_000))),
            "api/file2" => new(200, "application/octet-stream", Encoding.ASCII.GetBytes("second")),
            "api/upload" => BatchServerHandler.Json(200, $$"""{"requestId":"u","data":{{item.Body.Length}}}"""),
            _ => BatchServerHandler.Json(500, """{"requestId":"x","error":{"code":"INTERNAL_ERROR","message":"?"}}"""),
        };

        static (TestApi Api, BatchServerHandler Server) Create(Func<BatchServerHandler.ReceivedItem, BatchServerHandler.Answer>? answer = null)
        {
            BatchServerHandler server = new(answer ?? Route);
            return (new TestApi(server), server);
        }

        [Fact]
        public async Task JsonItems_ResultsAndPerItemErrors()
        {
            (TestApi api, BatchServerHandler server) = Create();
            BatchBuilder batch = api.Batch();
            batch.ContinueOnError = false;
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            BatchResultHandle<ProductDto> missing = batch.Add(api.CreateRequest().WithUrlGet("api/products/2")).As<ProductDto>();
            BatchVoidResultHandle deleted = batch.Add(api.CreateRequest().WithUrl("api/products/3", HttpMethod.Delete)).AsVoid();
            BatchResultHandle<ApiResponse<List<int>>> page = batch.Add(api.CreateRequest().WithUrlPostJson("api/ids", new { Page = 1 })).AsResponse<List<int>>();

            Assert.Throws<InvalidOperationException>(() => product.GetResult());
            await using BatchResult result = await batch.SendAsync();

            Assert.Equal(new Uri("http://localhost/api/$batch"), server.Request!.RequestUri);
            Assert.Equal("false", server.Request.Headers.GetValues(BatchWireConstants.ContinueOnErrorHeader).Single());
            Assert.Equal(["1", "2", "3", "4"], server.Received.Select(x => x.Id));
            Assert.Equal("""{"page":1}""", Encoding.UTF8.GetString(server.Received[3].Body));
            Assert.Equal("b1", result.RequestId);

            Assert.Equal("a", product.GetResult().Name);
            ApiException<ApiErrorResponse> ex = Assert.Throws<ApiException<ApiErrorResponse>>(() => missing.GetResult());
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
            Assert.Equal(ApiErrorCodes.NotFound, ex.ApiError!.Code);
            Assert.Equal("b1:2", ex.RequestId);
            Assert.Equal("api/products/2", ex.RequestUri!.OriginalString);
            deleted.GetResult();
            Assert.Equal(3, (await page.GetResultAsync()).Meta!.TotalPages);
        }

        [Fact]
        public async Task UploadsMovedToEnd_PartsMatchedByContentId()
        {
            // Add: 1 download, 2 upload, 3 download, 4 JSON. Request: 1, 3, 4, 2. Response (like the server): 4, 2, 1, 3.
            (TestApi api, BatchServerHandler server) = Create();
            server.JsonFirst = true;
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchResultHandle<int> upload = batch.Add(api.CreateRequest()
                .WithUrlPost("api/upload", new StreamContent(new MemoryStream(new byte[50_000])))).As<int>();
            BatchStreamHandle file2 = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();

            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(["1", "3", "4", "2"], server.Received.Select(x => x.Id));
            Assert.Equal(["1", "3", "4", "2"], result.Items.Select(x => x.Id));
            Assert.Equal(50_000, server.Received[3].Body.Length);
            // Both JSON results arrived before the downloads: readable in any order right away.
            Assert.Equal(50_000, upload.GetResult());
            Assert.Equal("a", product.GetResult().Name);

            // Downloads are forward-only among themselves.
            Stream stream = await file.OpenAsync();
            InvalidOperationException open = await Assert.ThrowsAsync<InvalidOperationException>(() => file2.OpenAsync());
            Assert.Contains("read it to end, dispose it, or call Skip()", open.Message);
            using (StreamReader reader = new(stream)) Assert.Equal(100_000, (await reader.ReadToEndAsync()).Length);
            Stream second = await file2.OpenAsync();
            await second.DisposeAsync();
            Assert.Equal("application/octet-stream", file2.Item.Response!.ContentType);
        }

        [Fact]
        public async Task JsonAfterDownloadOnWire_NeedsTheDownloadPassedFirst()
        {
            // Request order answered as is: the download is in front of the JSON part.
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Throws<InvalidOperationException>(() => product.GetResult());
            InvalidOperationException early = await Assert.ThrowsAsync<InvalidOperationException>(() => product.GetResultAsync());
            Assert.Contains("'1'", early.Message);
            file.Skip();
            Assert.Equal("a", (await product.GetResultAsync()).Name);
        }

        [Fact]
        public async Task DisposingStream_DrainsSoLaterItemsCanBeRead()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchStreamHandle file2 = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            (await file.OpenAsync()).Dispose();
            using StreamReader reader = new(await file2.OpenAsync());
            Assert.Equal("second", await reader.ReadToEndAsync());
        }

        [Fact]
        public async Task Skip_BeforeSend_DrainsWithoutOpening()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchStreamHandle file2 = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            file.Skip();
            await using BatchResult result = await batch.SendAsync();
            using StreamReader reader = new(await file2.OpenAsync());
            Assert.Equal("second", await reader.ReadToEndAsync());
            Assert.True(file.Item.IsSkipped);
            await Assert.ThrowsAsync<InvalidOperationException>(() => file.OpenAsync());
        }

        [Fact]
        public async Task Skip_CurrentStream_DrainsSoLaterItemsCanBeRead()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchStreamHandle file2 = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => file2.OpenAsync()); // strict: file not consumed yet
            file.Skip();
            using StreamReader reader = new(await file2.OpenAsync());
            Assert.Equal("second", await reader.ReadToEndAsync());
        }

        [Fact]
        public async Task Skip_AfterOpen_Throws()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            await using Stream stream = await file.OpenAsync();
            Assert.Throws<InvalidOperationException>(() => file.Skip());
        }

        [Fact]
        public async Task StreamItemErrorStatus_ThrowsApiError()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle bad = batch.Add(api.CreateRequest().WithUrlGet("api/unknown")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            ApiException<ApiErrorResponse> ex = await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(() => bad.OpenAsync());
            Assert.Equal(ApiErrorCodes.InternalError, ex.ApiError!.Code);
        }

        [Fact]
        public async Task ConnectionBrokenMidStream_FaultsThatItemAndLaterOnes()
        {
            // The response loses its last 1000 bytes: the end of 'file' and all of 'file2'.
            (TestApi api, _) = Create(item => item.Path == "api/file" ? Route(item) with { Truncate = true } : Route(item));
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file")).AsStream();
            BatchStreamHandle file2 = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            Stream stream = await file.OpenAsync();
            await Assert.ThrowsAsync<FormatException>(() => stream.CopyToAsync(Stream.Null));
            await stream.DisposeAsync();
            await Assert.ThrowsAnyAsync<ApiException>(() => file2.OpenAsync());
        }

        [Fact]
        public async Task MissingResponsePart_ThrowsBatchItemMissing()
        {
            (TestApi api, BatchServerHandler server) = Create();
            server.AnswerOnly = 1;
            BatchBuilder batch = api.Batch("custom/batch");
            batch.Add(api.CreateRequest().WithUrlGet("api/products/1"), "x");
            BatchResultHandle<ProductDto> second = batch.Add(api.CreateRequest().WithUrlGet("api/products/1"), "y").As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(new Uri("http://localhost/custom/batch"), server.Request!.RequestUri);
            Assert.Equal(ApiErrorKind.BatchItemMissing, Assert.Throws<ApiException>(() => second.GetResult()).Kind);
        }

        [Fact]
        public async Task WrongShape_ThrowsDeserializeFailed()
        {
            (TestApi api, _) = Create(_ => BatchServerHandler.Json(200, """{"data":"not a number"}"""));
            BatchBuilder batch = api.Batch();
            BatchResultHandle<int> handle = batch.Add(api.CreateRequest().WithUrlGet("api/x")).As<int>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal(ApiErrorKind.DeserializeFailed, Assert.ThrowsAny<ApiException>(() => handle.GetResult()).Kind);
        }

        [Fact]
        public async Task BatchLevelError_ThrowsOnSend()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.RequestEntityTooLarge,
                """{"requestId":"b3","error":{"code":"BATCH_TOO_LARGE","message":"too many"}}"""));
            BatchBuilder batch = api.Batch();
            batch.Add(api.CreateRequest().WithUrlGet("api/x"));
            ApiException<ApiErrorResponse> ex = await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(() => batch.SendAsync());
            Assert.Equal(ApiErrorCodes.BatchTooLarge, ex.ApiError!.Code);
            await Assert.ThrowsAsync<InvalidOperationException>(() => batch.SendAsync());
        }

        [Fact]
        public async Task NonMultipartSuccess_ThrowsDeserializeFailed()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, """{"requestId":"r"}"""));
            BatchBuilder batch = api.Batch();
            batch.Add(api.CreateRequest().WithUrlGet("api/x"));
            Assert.Equal(ApiErrorKind.DeserializeFailed, (await Assert.ThrowsAsync<ApiException>(() => batch.SendAsync())).Kind);
        }

        [Fact]
        public async Task Add_Rules()
        {
            (TestApi api, _) = Create();
            (TestApi other, _) = Create();
            BatchBuilder batch = api.Batch();
            batch.Add(api.CreateRequest().WithUrlGet("api/a"), "2");
            Assert.Throws<ArgumentException>(() => batch.Add(api.CreateRequest().WithUrlGet("api/b"), "2"));
            Assert.Throws<ArgumentException>(() => batch.Add(other.CreateRequest().WithUrlGet("api/b")));
            Assert.Throws<InvalidOperationException>(() => batch.Add(api.CreateRequest()));
            BatchItemHandle handle = batch.Add(api.CreateRequest().WithUrlGet("api/file"));
            Assert.Equal("3", handle.Id);
            Assert.Throws<NotSupportedException>(() => handle.As<Stream>());
            await using BatchResult result = await batch.SendAsync();
            Assert.Throws<InvalidOperationException>(() => handle.AsStream());
            await Assert.ThrowsAsync<InvalidOperationException>(() => api.Batch().SendAsync());
        }
    }
}
