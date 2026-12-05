using Xunit;

namespace TqkLibrary.Asp.ToolKit.Integration.Tests
{
    public class HttpClientStreamWrapperTests
    {
        sealed class CountingStream : MemoryStream
        {
            public int DisposeCount;
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    DisposeCount++;
                base.Dispose(disposing);
            }
        }

        [Fact]
        public async Task DisposeAsync_DisposesInnerStreamOnce()
        {
            var inner = new CountingStream();
            var wrapper = new HttpClientStreamWrapper(new HttpResponseMessage(), inner);

            await wrapper.DisposeAsync();

            Assert.Equal(1, inner.DisposeCount);
        }
    }
}
