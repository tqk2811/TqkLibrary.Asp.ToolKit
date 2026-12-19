using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Extensions;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests
{
    public class ContractConventionTests
    {
        [Fact]
        public async Task RouteAndBindings_ComeFromContract()
        {
            await using TestApp app = await TestApp.StartAsync();
            ProductDto product = await app.Api.CreateRequest().WithUrlGet("api/products/5").ExecuteApiAsync<ProductDto>();
            Assert.Equal("p5", product.Name);

            string search = await app.Api.CreateRequest().WithUrlGet("api/products/search?name=a").WithHeader("X-Tenant", "t1").ExecuteApiAsync<string>();
            Assert.Equal("a@t1", search);
        }

        [Fact]
        public async Task HttpMethod_ComesFromContract()
        {
            await using TestApp app = await TestApp.StartAsync();
            using HttpResponseMessage response = await app.Api.CreateRequest().WithUrlPostJson("api/products/5", new { }).WithCheckStatusCode(false).ExecuteAsync();
            Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        }

        [Fact]
        public async Task SuccessStatus_ComesFromContract()
        {
            await using TestApp app = await TestApp.StartAsync();
            using HttpResponseMessage created = await app.Api.CreateRequest().WithUrlPostJson("api/products", new { Name = "n" }).ExecuteAsync();
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            Assert.Contains("\"name\":\"n\"", await created.Content.ReadAsStringAsync());

            using HttpResponseMessage deleted = await app.Api.CreateRequest().WithUrl("api/products/1", HttpMethod.Delete).ExecuteAsync();
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        [Fact]
        public async Task StreamBody_BindsRawRequestBody()
        {
            await using TestApp app = await TestApp.StartAsync();
            using HttpResponseMessage response = await app.Api.CreateRequest()
                .WithUrlPost("api/files/upload", new StreamContent(new MemoryStream(new byte[12345]))).ExecuteAsync();
            Assert.Contains("\"data\":12345", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task ActionRouteDifferentFromContract_Throws()
        {
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await using TestApp app = await TestApp.StartAsync(null, typeof(ConflictController));
                _ = app.Services.GetRequiredService<EndpointDataSource>().Endpoints;
            });
            Assert.Contains("api/conflict/b", ex.Message);
            Assert.Contains("api/conflict/a", ex.Message);
        }

        [Fact]
        public async Task ValidationError_IsEnvelope()
        {
            await using TestApp app = await TestApp.StartAsync();
            ApiException<ApiErrorResponse> ex = await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(
                () => app.Api.CreateRequest().WithUrlPostJson("api/products", new { }).ExecuteApiAsync<ProductDto>());
            Assert.Equal(ApiErrorCodes.ValidationFailed, ex.ApiError!.Code);
        }
    }
}
