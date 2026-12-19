using Newtonsoft.Json.Linq;
using System.Net;
using TqkLibrary.Asp.ToolKit.ViewModels.Batch;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class ToBatchItemTests
    {
        readonly TestApi _api = new(new FakeHandler(HttpStatusCode.OK, "{}"));

        [Fact]
        public void Get_WithQueryAndHeader()
        {
            BatchRequestItem item = _api.CreateRequest()
                .WithUrlGet(new UrlBuilder("api/products").WithParam("page", 2))
                .WithHeader("Accept-Language", "vi")
                .ToBatchItem("a");
            Assert.Equal("a", item.Id);
            Assert.Equal("GET", item.Method);
            Assert.Equal("api/products?page=2", item.Path);
            Assert.Equal(["vi"], item.Headers!["accept-language"]);
            Assert.Null(item.Body);
        }

        [Fact]
        public void PostJson_BodyIsJTokenWithClientSettings()
        {
            BatchRequestItem item = _api.CreateRequest().WithUrlPostJson("/api/orders", new { ProductId = 3 }).ToBatchItem("1");
            Assert.Equal("POST", item.Method);
            Assert.Equal("api/orders", item.Path);
            Assert.Equal(3, Assert.IsAssignableFrom<JToken>(item.Body).Value<int>("productId"));
        }

        [Fact]
        public void AbsoluteUriUnderBaseAddress_BecomesRelative()
        {
            BatchRequestItem item = _api.CreateRequest().WithUrlGet("http://localhost/api/x?y=1").ToBatchItem("1");
            Assert.Equal("api/x?y=1", item.Path);
        }

        [Fact]
        public void AbsoluteUriOutsideBaseAddress_Throws()
            => Assert.Throws<InvalidOperationException>(() => _api.CreateRequest().WithUrlGet("http://other/api/x").ToBatchItem("1"));

        [Fact]
        public void NonJsonBody_Throws()
            => Assert.Throws<InvalidOperationException>(() => _api.CreateRequest()
                .WithUrlPost("api/upload", new StreamContent(new MemoryStream([1, 2])))
                .ToBatchItem("1"));

        [Fact]
        public void NoUrl_Throws()
            => Assert.Throws<InvalidOperationException>(() => _api.CreateRequest().ToBatchItem("1"));
    }
}
