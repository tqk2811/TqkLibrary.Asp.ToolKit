using System.Net;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Extensions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class RequestBuilderApiExtensionsTests
    {
        static TestApi Create(HttpStatusCode status, string body, string? requestIdHeader = null)
            => new(new FakeHandler(status, body, requestIdHeader));

        [Fact]
        public async Task ExecuteApiAsync_UnwrapsData()
        {
            TestApi api = Create(HttpStatusCode.OK, """{"requestId":"req_1","data":{"name":"a"}}""");
            ProductDto product = await api.CreateRequest().WithUrlGet("api/products/1").ExecuteApiAsync<ProductDto>();
            Assert.Equal("a", product.Name);
        }

        [Fact]
        public async Task ExecuteApiAsync_MissingData_Throws()
        {
            TestApi api = Create(HttpStatusCode.OK, """{"requestId":"req_1"}""");
            await Assert.ThrowsAsync<ApiException>(() => api.CreateRequest().WithUrlGet("api/products/1").ExecuteApiAsync<ProductDto>());
        }

        [Fact]
        public async Task ExecuteApiResponseAsync_KeepsMeta()
        {
            TestApi api = Create(HttpStatusCode.OK,
                """{"requestId":"req_2","data":[{"name":"a"}],"meta":{"page":1,"pageSize":10,"total":11,"totalPages":2}}""");
            ApiResponse<List<ProductDto>> response = await api.CreateRequest().WithUrlGet("api/products").ExecuteApiResponseAsync<List<ProductDto>>();
            Assert.Equal("req_2", response.RequestId);
            Assert.Equal(2, response.Meta!.TotalPages);
        }

        [Fact]
        public async Task ErrorResponse_ExposesApiErrorAndRequestId()
        {
            TestApi api = Create(HttpStatusCode.NotFound,
                """{"requestId":"req_3","error":{"code":"PRODUCT_NOT_FOUND","message":"nope","fields":[{"field":"name","code":"FIELD_REQUIRED","message":"m"}]}}""");

            ApiException<ApiErrorResponse> ex = await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(
                () => api.CreateRequest().WithUrlGet("api/products/1").ExecuteApiAsync<ProductDto>());
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
            Assert.Equal("PRODUCT_NOT_FOUND", ex.Body!.Error.Code);
            Assert.Equal("PRODUCT_NOT_FOUND", ex.ApiError!.Code);
            Assert.Equal("req_3", ex.RequestId);
            Assert.Contains("PRODUCT_NOT_FOUND", ex.Message);
        }

        [Fact]
        public async Task ExecuteApiVoidAsync_EmptySuccess_DoesNotThrow()
        {
            TestApi api = Create(HttpStatusCode.OK, "");
            await api.CreateRequest().WithUrl("api/products/1", HttpMethod.Delete).ExecuteApiVoidAsync();
        }

        [Fact]
        public async Task PlainExecute_ErrorEnvelope_StillParsesApiError()
        {
            TestApi api = Create(HttpStatusCode.Conflict, """{"requestId":"req_4","error":{"code":"CONFLICT","message":"c"}}""");
            ApiException ex = await Assert.ThrowsAnyAsync<ApiException>(() => api.CreateRequest().WithUrlGet("api/x").ExecuteAsync<string>());
            Assert.Equal(ApiErrorCodes.Conflict, ex.ApiError!.Code);
            Assert.Equal("req_4", ex.RequestId);
        }

        [Fact]
        public async Task NonJsonError_RequestIdFromHeader()
        {
            TestApi api = Create(HttpStatusCode.BadGateway, "<html>bad gateway</html>", requestIdHeader: "req_h");
            ApiException ex = await Assert.ThrowsAnyAsync<ApiException>(() => api.CreateRequest().WithUrlGet("api/x").ExecuteApiAsync<ProductDto>());
            Assert.Null(ex.ApiError);
            Assert.Equal("req_h", ex.RequestId);
        }

        [Fact]
        public async Task DefaultJsonSettings_CamelCaseAndIgnoreNull()
        {
            TestApi api = Create(HttpStatusCode.OK, """{"requestId":"r"}""");
            await api.CreateRequest().WithUrlPostJson("api/x", new { FirstName = "a", Missing = (string?)null }).ExecuteApiVoidAsync();
            Assert.Equal("""{"firstName":"a"}""", api.Handler!.Requests[0].Body);
        }
    }
}
