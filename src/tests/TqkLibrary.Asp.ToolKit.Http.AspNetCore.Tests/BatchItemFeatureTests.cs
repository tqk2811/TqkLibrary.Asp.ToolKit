using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using System.Buffers;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Batch;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests
{
    public class BatchItemFeatureTests
    {
        static BatchItemResponseFeature CreateResponse(IHttpBodyControlFeature? bodyControl = null)
        {
            DefaultHttpContext context = new();
            context.Response.Body = new MemoryStream();
            return new BatchItemResponseFeature(new BatchResponseWriter(context), "1", bodyControl);
        }

        sealed class BodyControl : IHttpBodyControlFeature
        {
            public bool AllowSynchronousIO { get; set; }
        }

        [Fact]
        public async Task StatusAndHeaders_ReadOnlyAfterStart()
        {
            BatchItemResponseFeature response = CreateResponse();
            response.Headers["X-Before"] = "1";
            await response.StartAsync();
            Assert.Throws<InvalidOperationException>(() => response.StatusCode = 500);
            Assert.Throws<InvalidOperationException>(() => response.ReasonPhrase = "x");
            Assert.Throws<InvalidOperationException>(() => response.Headers["X-After"] = "1");
            Assert.Throws<InvalidOperationException>(() => response.Headers = new HeaderDictionary());
        }

        [Fact]
        public async Task Complete_CompletesPipeWriter()
        {
            BatchItemResponseFeature response = CreateResponse();
            response.Writer.Write("ab"u8);
            await response.CompleteAsync();
            Assert.True(response.HasStarted);
            Assert.Throws<InvalidOperationException>(() => response.Writer.GetMemory());
        }

        [Fact]
        public void SynchronousWrite_FollowsAllowSynchronousIO()
        {
            Assert.Throws<InvalidOperationException>(() => CreateResponse().Stream.Write(new byte[1]));
            Assert.Throws<InvalidOperationException>(() => CreateResponse().Stream.Flush());
            CreateResponse(new BodyControl { AllowSynchronousIO = true }).Stream.Write(new byte[1]);
        }

        [Fact]
        public void SynchronousRead_FollowsAllowSynchronousIO()
        {
            BatchItemMaxRequestBodySizeFeature limit = new(null);
            Assert.Throws<InvalidOperationException>(() => new BatchPartBodyStream(new MemoryStream(new byte[3]), limit, null).Read(new byte[3]));
            Assert.Equal(3, new BatchPartBodyStream(new MemoryStream(new byte[3]), limit, new BodyControl { AllowSynchronousIO = true }).Read(new byte[3]));
        }

        [Fact]
        public async Task SizeLimit_ReadOnlyOnceReading()
        {
            BatchItemMaxRequestBodySizeFeature limit = new(5);
            BatchPartBodyStream body = new(new MemoryStream(new byte[10]), limit, null);
            Assert.False(limit.IsReadOnly);
            limit.MaxRequestBodySize = 4;
            await Assert.ThrowsAnyAsync<Exception>(async () => await body.ReadAsync(new byte[10]));
            Assert.True(limit.IsReadOnly);
            Assert.Throws<InvalidOperationException>(() => limit.MaxRequestBodySize = 100);
        }
    }
}
