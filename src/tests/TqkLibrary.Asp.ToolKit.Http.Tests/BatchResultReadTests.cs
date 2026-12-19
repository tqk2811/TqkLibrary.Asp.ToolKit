using System.Text;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Tests
{
    /// <summary>Reading a batch response: Content-ID matching, cancellation, disposal, concurrency and handle modes.</summary>
    public class BatchResultReadTests
    {
        static BatchServerHandler.Answer Route(BatchServerHandler.ReceivedItem item) => item.Path switch
        {
            "api/products/1" => BatchServerHandler.Json(200, """{"requestId":"b1:1","data":{"name":"a"}}"""),
            "api/big" => new(200, "application/octet-stream", new byte[3_000_000]),
            "api/file2" => new(200, "application/octet-stream", Encoding.ASCII.GetBytes("second")),
            _ => BatchServerHandler.Json(500, """{"requestId":"x","error":{"code":"INTERNAL_ERROR","message":"?"}}"""),
        };

        static (TestApi Api, BatchServerHandler Server) Create()
        {
            BatchServerHandler server = new(Route);
            return (new TestApi(server), server);
        }

        [Fact]
        public async Task PartForUnknownId_FaultsTheBatch()
        {
            (TestApi api, BatchServerHandler server) = Create();
            server.ResponseId = id => id + "-other";
            BatchBuilder batch = api.Batch();
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            Assert.Contains("matches no item", Assert.ThrowsAny<ApiException>(() => product.GetResult()).Message);
        }

        [Fact]
        public async Task CancelledWhileWaitingBetweenParts_DoesNotFaultTheBatch()
        {
            (TestApi api, BatchServerHandler server) = Create();
            server.HoldAfterParts = 1;
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            await using BatchResult result = await batch.SendAsync();
            await (await file.OpenAsync()).CopyToAsync(Stream.Null);

            using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => product.GetResultAsync(cancel.Token));
            server.ReleaseRest();
            Assert.Equal("a", (await product.GetResultAsync()).Name);
        }

        [Fact]
        public async Task ConcurrentReads_FailFast()
        {
            (TestApi api, BatchServerHandler server) = Create();
            server.HoldAfterParts = 0;
            BatchBuilder batch = api.Batch();
            BatchResultHandle<ProductDto> product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            Task<BatchResult> send = batch.SendAsync();
            // SendAsync is waiting for the first part; a second reader must not interleave with it.
            await Task.Delay(50);
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => product.GetResultAsync());
            Assert.Contains("not thread-safe", ex.Message);
            server.ReleaseRest();
            await using BatchResult result = await send;
            Assert.Equal("a", product.GetResult().Name);
        }

        [Fact]
        public async Task DisposingLargeStreamWithLaterItems_StopsAtDrainLimit()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            batch.MaxDrainBytes = 100_000;
            BatchStreamHandle big = batch.Add(api.CreateRequest().WithUrlGet("api/big")).AsStream();
            BatchStreamHandle after = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            (await big.OpenAsync()).Dispose();
            Assert.Contains("bytes left", (await Assert.ThrowsAnyAsync<ApiException>(() => after.OpenAsync())).Message);
        }

        [Fact]
        public async Task DisposingLastStream_DoesNotDrain()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            batch.MaxDrainBytes = 10;
            BatchStreamHandle big = batch.Add(api.CreateRequest().WithUrlGet("api/big")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            Stream stream = await big.OpenAsync();
            await stream.DisposeAsync();
            Assert.Equal(200, big.Item.Response!.StatusCode);
        }

        [Fact]
        public async Task StreamOpenedTwice_SaysAlreadyOpened()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchStreamHandle file = batch.Add(api.CreateRequest().WithUrlGet("api/file2")).AsStream();
            await using BatchResult result = await batch.SendAsync();
            await using Stream stream = await file.OpenAsync();
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => file.OpenAsync());
            Assert.Contains("already opened", ex.Message);
        }

        [Fact]
        public void ConflictingModes_Throw()
        {
            (TestApi api, _) = Create();
            BatchBuilder batch = api.Batch();
            BatchItemHandle streamed = batch.Add(api.CreateRequest().WithUrlGet("api/file2"));
            streamed.AsStream();
            Assert.Contains("stream item", Assert.Throws<InvalidOperationException>(() => streamed.As<ProductDto>()).Message);
            Assert.Throws<InvalidOperationException>(() => streamed.AsVoid());
            BatchItemHandle json = batch.Add(api.CreateRequest().WithUrlGet("api/products/1"));
            json.As<ProductDto>();
            json.AsVoid();
            Assert.Contains("read as JSON", Assert.Throws<InvalidOperationException>(() => json.AsStream()).Message);
        }

        [Fact]
        public async Task TokenChangedAfterAdd_RejectedAtSend()
        {
            (TestApi api, _) = Create();
            api.SetBearerToken("a");
            BatchBuilder batch = api.Batch();
            batch.Add(api.CreateRequest().WithUrlGet("api/products/1").WithHeader("Authorization", "Bearer a"));
            api.SetBearerToken("b");
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => batch.SendAsync());
            Assert.Contains("no longer matches", ex.Message);
        }
    }
}
