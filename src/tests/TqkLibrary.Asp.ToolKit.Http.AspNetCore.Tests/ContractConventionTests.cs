using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using TqkLibrary.Asp.ToolKit.Contracts.Exceptions;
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

        static async Task<ApiContractException> StartExpectingContractErrorAsync(params Type[] controllers)
            => await Assert.ThrowsAsync<ApiContractException>(async () =>
            {
                await using TestApp app = await TestApp.StartAsync(null, controllers);
                _ = app.Services.GetRequiredService<EndpointDataSource>().Endpoints;
            });

        [Fact]
        public async Task ActionRouteDifferentFromContract_Throws()
        {
            ApiContractException ex = await StartExpectingContractErrorAsync(typeof(ConflictController));
            Assert.Contains("ConflictController.GetAsync implements IConflictContract.GetAsync", ex.Message);
            Assert.Contains("'api/conflict/b'", ex.Message);
            Assert.Contains("'api/conflict/a'", ex.Message);
        }

        [Theory]
        [InlineData(typeof(StrictControllerRouteMismatchController), "implements IStrictContract: the controller route is 'api/other' but the contract route prefix is 'api/strict'")]
        [InlineData(typeof(StrictHttpMethodMismatchController), "GetAsync implements IStrictContract.GetAsync: the action HTTP method is 'PUT' but the contract method is 'GET'")]
        [InlineData(typeof(StrictExtraHttpMethodController), "the action HTTP method is 'GET,PUT' but the contract method is 'GET'")]
        [InlineData(typeof(StrictBindingSourceMismatchController), "parameter 'id' is bound from Query but the contract binds it from Path")]
        [InlineData(typeof(StrictBindingNameMismatchController), "parameter 'tenant' is bound by name 'X-Other' but the contract name is 'X-Tenant'")]
        [InlineData(typeof(StrictStatusMismatchController), "CreateAsync implements IStrictContract.CreateAsync: the action declares success status 200 but the contract status is 201")]
        public async Task ControllerContradictingContract_Throws(Type controller, string expected)
        {
            ApiContractException ex = await StartExpectingContractErrorAsync(controller);
            Assert.Contains(expected, ex.Message);
        }

        [Fact]
        public async Task SeveralMismatches_AreListedTogether()
        {
            ApiContractException ex = await StartExpectingContractErrorAsync(typeof(StrictHttpMethodMismatchController), typeof(StrictStatusMismatchController));
            Assert.Contains("StrictHttpMethodMismatchController.GetAsync", ex.Message);
            Assert.Contains("StrictStatusMismatchController.CreateAsync", ex.Message);
        }

        [Fact]
        public async Task RedundantDeclarationsEqualToContract_AreAllowed()
        {
            await using TestApp app = await TestApp.StartAsync(null, typeof(StrictController));
            string got = await app.Api.CreateRequest().WithUrlGet("api/strict/5").WithHeader("X-Tenant", "t1").ExecuteApiAsync<string>();
            Assert.Equal("5@t1", got);

            using HttpResponseMessage created = await app.Api.CreateRequest().WithUrlPostJson("api/strict/items", new { Name = "n" }).ExecuteAsync();
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);

            string search = await app.Api.CreateRequest().WithUrlGet("api/strict/search?q=abc").ExecuteApiAsync<string>();
            Assert.Equal("abc", search);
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
