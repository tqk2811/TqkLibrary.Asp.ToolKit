using System.Net;
using TqkLibrary.Asp.ToolKit.Http.Batch.Models;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    public class ToBatchPartTests
    {
        readonly TestApi _api = new(new FakeHandler(HttpStatusCode.OK, "{}"));

        [Fact]
        public async Task Get_WithQueryAndHeader()
        {
            BatchRequestPart part = _api.CreateRequest()
                .WithUrlGet(new UrlBuilder("api/products").WithParam("page", 2))
                .WithHeader("Accept-Language", "vi")
                .ToBatchPart("a");
            Assert.Equal(("a", "GET", "api/products?page=2"), (part.Id, part.Method, part.PathAndQuery));
            Assert.Equal("vi", Assert.Single(part.Headers).Value);
            Assert.Null(part.Content);
            Assert.False(part.IsStreamBody);
            await Task.CompletedTask;
        }

        [Fact]
        public async Task PostJson_UsesClientJsonOptions()
        {
            BatchRequestPart part = _api.CreateRequest().WithUrlPostJson("/api/orders", new { ProductId = 3 }).ToBatchPart("1");
            Assert.Equal("api/orders", part.PathAndQuery);
            Assert.False(part.IsStreamBody);
            Assert.Equal("""{"productId":3}""", await part.Content!.ReadAsStringAsync());
        }

        [Fact]
        public void StreamBody_IsStreamItem()
        {
            BatchRequestPart part = _api.CreateRequest().WithUrlPost("api/upload", new StreamContent(new MemoryStream([1, 2]))).ToBatchPart("1");
            Assert.True(part.IsStreamBody);
        }

        [Fact]
        public void BufferedBodies_KeepTheirPosition()
        {
            Assert.False(_api.CreateRequest().WithUrlPost("api/login", new FormUrlEncodedContent([new("a", "b")])).ToBatchPart("1").IsStreamBody);
            Assert.False(_api.CreateRequest().WithUrlPost("api/text", new StringContent("x")).ToBatchPart("2").IsStreamBody);
        }

        [Fact]
        public void AbsoluteUriUnderBaseAddress_BecomesRelative()
            => Assert.Equal("api/x?y=1", _api.CreateRequest().WithUrlGet("http://localhost/api/x?y=1").ToBatchPart("1").PathAndQuery);

        [Fact]
        public void AbsoluteUriOutsideBaseAddress_Throws()
            => Assert.Throws<InvalidOperationException>(() => _api.CreateRequest().WithUrlGet("http://other/api/x").ToBatchPart("1"));

        [Fact]
        public void NoUrl_Throws()
            => Assert.Throws<InvalidOperationException>(() => _api.CreateRequest().ToBatchPart("1"));
    }
}
