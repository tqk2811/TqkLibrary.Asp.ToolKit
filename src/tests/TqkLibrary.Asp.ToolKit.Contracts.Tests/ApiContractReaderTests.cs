using TqkLibrary.Asp.ToolKit.Contracts.Attributes;
using TqkLibrary.Asp.ToolKit.Contracts.Enums;
using TqkLibrary.Asp.ToolKit.Contracts.Exceptions;
using TqkLibrary.Asp.ToolKit.Contracts.Helpers;
using TqkLibrary.Asp.ToolKit.Contracts.Models;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Contracts.Tests
{
    public class ApiContractReaderTests
    {
        public sealed class ProductDto
        {
            public string Name { get; set; } = string.Empty;
        }

        [ApiRoute("api/products")]
        public interface IProductApi
        {
            [ApiGet("{id}")] Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken);
            [ApiGet] Task<List<ProductDto>> ListAsync(int page, string? search, int[] tags);
            [ApiPost, ApiStatusCode(201)] Task<ProductDto> CreateAsync(ProductDto product);
            [ApiPut("{id}")] Task UpdateAsync(int id, ProductDto product, [ApiFromHeader("If-Match")] string etag);
            [ApiDelete("{productId}")] Task DeleteAsync([ApiFromRoute("productId")] int id, [ApiFromQuery("hard")] bool permanent);
            [ApiGet("{id}/file")] Task<Stream> DownloadAsync(int id);
            [ApiPost("/api/other")] Task<byte[]> RawAsync([ApiFromBody] string text);
            [ApiPut("{id}/file")] Task UploadAsync(int id, Stream content);
        }

        public interface INoAttribute { Task DoAsync(); }
        public interface ISyncReturn { [ApiGet] int Get(); }
        public interface ITwoBodies { [ApiPost] Task PostAsync(ProductDto a, [ApiFromBody] ProductDto b); }
        public interface IGetBody { [ApiGet] Task GetAsync([ApiFromBody] ProductDto a); }
        public interface IMissingRouteParameter { [ApiGet("{id}")] Task GetAsync(); }
        public interface IRouteNotInTemplate { [ApiGet] Task GetAsync([ApiFromRoute] int id); }

        static ApiOperation Op(string name)
            => new ApiContractReader().GetOperations(typeof(IProductApi)).Single(x => x.Method.Name == name);

        static ApiParameterSource Source(ApiOperation op, string parameterName)
            => op.Parameters.Single(x => x.Parameter.Name == parameterName).Source;

        [Fact]
        public void Get_RouteAndIgnoredToken()
        {
            ApiOperation op = Op(nameof(IProductApi.GetAsync));
            Assert.Equal("GET", op.HttpMethod);
            Assert.Equal("api/products/{id}", op.RouteTemplate);
            Assert.Equal(typeof(ProductDto), op.ResultType);
            Assert.Equal(ApiParameterSource.Route, Source(op, "id"));
            Assert.Equal(ApiParameterSource.Ignored, Source(op, "cancellationToken"));
            Assert.False(op.IsStreamResult);
            Assert.Equal(200, op.SuccessStatusCode);
        }

        [Fact]
        public void Get_SimpleAndCollectionParameters_AreQuery()
        {
            ApiOperation op = Op(nameof(IProductApi.ListAsync));
            Assert.All(op.Parameters, x => Assert.Equal(ApiParameterSource.Query, x.Source));
        }

        [Fact]
        public void Post_ComplexDefaultsToBody_AndStatusCode()
        {
            ApiOperation op = Op(nameof(IProductApi.CreateAsync));
            Assert.Equal(ApiParameterSource.Body, Source(op, "product"));
            Assert.Equal(201, op.SuccessStatusCode);
        }

        [Fact]
        public void Put_MixesRouteBodyHeader()
        {
            ApiOperation op = Op(nameof(IProductApi.UpdateAsync));
            Assert.Null(op.ResultType);
            Assert.Equal(ApiParameterSource.Route, Source(op, "id"));
            Assert.Equal(ApiParameterSource.Body, Source(op, "product"));
            ApiOperationParameter etag = op.Parameters.Single(x => x.Parameter.Name == "etag");
            Assert.Equal(ApiParameterSource.Header, etag.Source);
            Assert.Equal("If-Match", etag.Name);
            Assert.True(etag.IsExplicit);
        }

        [Fact]
        public void Delete_ExplicitNames()
        {
            ApiOperation op = Op(nameof(IProductApi.DeleteAsync));
            Assert.Equal("productId", op.Parameters[0].Name);
            Assert.Equal(ApiParameterSource.Route, op.Parameters[0].Source);
            Assert.Equal("hard", op.Parameters[1].Name);
            Assert.Equal(ApiParameterSource.Query, op.Parameters[1].Source);
        }

        [Fact]
        public void StreamResultsAndBodies_AreFlagged()
        {
            Assert.True(Op(nameof(IProductApi.DownloadAsync)).IsStreamResult);
            ApiOperation upload = Op(nameof(IProductApi.UploadAsync));
            Assert.True(upload.HasStreamBody);
            Assert.Equal(ApiParameterSource.Body, Source(upload, "content"));
            ApiOperation raw = Op(nameof(IProductApi.RawAsync));
            Assert.False(raw.IsStreamResult);
            Assert.False(raw.HasStreamBody);
            Assert.Equal("api/other", raw.RouteTemplate);
            Assert.Equal(ApiParameterSource.Body, raw.Parameters[0].Source);
        }

        [Theory]
        [InlineData(typeof(INoAttribute))]
        [InlineData(typeof(ISyncReturn))]
        [InlineData(typeof(ITwoBodies))]
        [InlineData(typeof(IGetBody))]
        [InlineData(typeof(IMissingRouteParameter))]
        [InlineData(typeof(IRouteNotInTemplate))]
        [InlineData(typeof(ProductDto))]
        public void InvalidContracts_Throw(Type contractType)
            => Assert.Throws<ApiContractException>(() => new ApiContractReader().GetOperations(contractType));

        [Fact]
        public void GetOperation_ByMethod()
        {
            ApiOperation op = ApiContractReader.Default.GetOperation(typeof(IProductApi).GetMethod(nameof(IProductApi.CreateAsync))!);
            Assert.Equal("POST", op.HttpMethod);
        }

        [Theory]
        [InlineData(typeof(int?), true)]
        [InlineData(typeof(DayOfWeek), true)]
        [InlineData(typeof(Guid), true)]
        [InlineData(typeof(List<string>), false)]
        [InlineData(typeof(ProductDto), false)]
        public void IsSimpleType(Type type, bool expected) => Assert.Equal(expected, ApiBindingRules.IsSimpleType(type));
    }
}
