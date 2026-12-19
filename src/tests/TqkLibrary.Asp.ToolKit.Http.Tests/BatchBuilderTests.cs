using Newtonsoft.Json.Linq;
using System.Net;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using TqkLibrary.Asp.ToolKit.Http.Enums;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class BatchBuilderTests
    {
        const string BatchResponseJson = """
            {"requestId":"b1","items":[
              {"id":"1","status":200,"body":{"requestId":"b1:1","data":{"name":"a"}}},
              {"id":"2","status":404,"body":{"requestId":"b1:2","error":{"code":"NOT_FOUND","message":"missing"}}},
              {"id":"3","status":204},
              {"id":"4","status":200,"body":{"requestId":"b1:4","data":[1,2],"meta":{"page":1,"pageSize":2,"total":5,"totalPages":3}}}
            ]}
            """;

        [Fact]
        public async Task SendAsync_PostsOneRequestAndCompletesHandles()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, BatchResponseJson));
            BatchBuilder batch = api.Batch();
            batch.ContinueOnError = false;
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            BatchResultHandle<ProductDto> missing = batch.Add(api.CreateRequest().WithUrlGet("api/products/2")).As<ProductDto>();
            BatchVoidResultHandle deleted = batch.Add(api.CreateRequest().WithUrl("api/products/3", HttpMethod.Delete)).AsVoid();
            BatchResultHandle<ApiResponse<List<int>>> page = batch.Add(api.CreateRequest().WithUrlPostJson("api/ids", new { Page = 1 })).AsResponse<List<int>>();

            Assert.Throws<InvalidOperationException>(() => product.GetResult());
            await batch.SendAsync();

            var sent = Assert.Single(api.Handler.Requests);
            Assert.Equal(HttpMethod.Post, sent.Method);
            Assert.Equal(new Uri("http://localhost/api/$batch"), sent.Uri);
            JObject body = JObject.Parse(sent.Body!);
            Assert.False(body.Value<bool>("continueOnError"));
            Assert.Equal(4, ((JArray)body["items"]!).Count);
            Assert.Equal("api/products/2", body["items"]![1]!.Value<string>("path"));
            Assert.Equal(1, body["items"]![3]!["body"]!.Value<int>("page"));

            Assert.Equal("a", product.GetResult().Name);
            Assert.True(product.Item.IsCompleted);

            ApiException<ApiErrorResponse> ex = Assert.Throws<ApiException<ApiErrorResponse>>(() => missing.GetResult());
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
            Assert.Equal(ApiErrorCodes.NotFound, ex.ApiError!.Code);
            Assert.Equal("b1:2", ex.RequestId);
            Assert.Equal("api/products/2", ex.RequestUri!.OriginalString);
            Assert.Contains("NOT_FOUND", ex.Message);

            deleted.GetResult();
            Assert.Equal(3, page.GetResult().Meta!.TotalPages);
            Assert.Equal([1, 2], page.GetResult().Data);
        }

        [Fact]
        public async Task MissingResponseItem_ThrowsBatchItemMissing()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, """{"requestId":"b2","items":[]}"""));
            BatchBuilder batch = api.Batch("custom/batch");
            BatchResultHandle<ProductDto> handle = batch.Add(api.CreateRequest().WithUrlGet("api/x"), "x").As<ProductDto>();
            await batch.SendAsync();
            Assert.Equal(new Uri("http://localhost/custom/batch"), api.Handler.Requests[0].Uri);
            ApiException ex = Assert.Throws<ApiException>(() => handle.GetResult());
            Assert.Equal(ApiErrorKind.BatchItemMissing, ex.Kind);
        }

        [Fact]
        public async Task SuccessItemWithWrongShape_ThrowsDeserializeFailed()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, """{"requestId":"b","items":[{"id":"1","status":200,"body":{"data":"not a number"}}]}"""));
            BatchBuilder batch = api.Batch();
            BatchResultHandle<ApiResponse<int>> handle = batch.Add(api.CreateRequest().WithUrlGet("api/x")).AsResponse<int>();
            await batch.SendAsync();
            ApiException ex = Assert.ThrowsAny<ApiException>(() => handle.GetResult());
            Assert.Equal(ApiErrorKind.DeserializeFailed, ex.Kind);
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
        public void Add_Rules()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, "{}"));
            TestApi other = new(new FakeHandler(HttpStatusCode.OK, "{}"));
            BatchBuilder batch = api.Batch();
            batch.Add(api.CreateRequest().WithUrlGet("api/a"), "a");
            Assert.Throws<ArgumentException>(() => batch.Add(api.CreateRequest().WithUrlGet("api/b"), "a"));
            Assert.Throws<ArgumentException>(() => batch.Add(other.CreateRequest().WithUrlGet("api/b")));
            Assert.Throws<InvalidOperationException>(() => batch.Add(api.CreateRequest().WithUrlPost("api/f", new ByteArrayContent([1]))));
            BatchItemHandle handle = batch.Add(api.CreateRequest().WithUrlGet("api/file"));
            Assert.Throws<NotSupportedException>(() => handle.As<Stream>());
            Assert.Throws<NotSupportedException>(() => handle.AsResponse<byte[]>());
            Assert.Equal(2, batch.Count);
        }

        [Fact]
        public async Task EmptyBatch_Throws()
        {
            TestApi api = new(new FakeHandler(HttpStatusCode.OK, "{}"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => api.Batch().SendAsync());
        }
    }
}
