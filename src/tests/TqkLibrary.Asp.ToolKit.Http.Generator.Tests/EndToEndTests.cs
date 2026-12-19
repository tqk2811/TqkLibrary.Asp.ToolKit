using System.Net;
using TqkLibrary.Asp.ToolKit.Http.Batch;
using TqkLibrary.Asp.ToolKit.Http.Exceptions;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Clients;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.Http.Requests.Helpers;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests
{
    /// <summary>Generated client against a controller implementing the same contract (AddApiContracts) on TestServer.</summary>
    public class EndToEndTests
    {
        [Fact]
        public async Task SingleCalls_Json_Void_Query_Header()
        {
            await using TestApp app = await TestApp.StartAsync();
            IItemContract client = app.Client;

            ItemDto item = await client.GetAsync(5);
            Assert.Equal("item5", item.Name);
            Assert.Equal(7, (await client.CreateAsync(new ItemDto { Name = "new" })).Id);
            await client.DeleteAsync(3);
            Assert.Equal(42, await client.TotalAsync());
            Assert.Equal("a b|1,2|x,y|t1", await client.SearchAsync("a b", [1, 2], new[] { "x", "y" }.Where(_ => true), "t1"));
            Assert.Equal("|||", await client.SearchAsync(null, null, null, null));
        }

        [Fact]
        public async Task SingleCall_ErrorStatus_ThrowsApiException()
        {
            await using TestApp app = await TestApp.StartAsync();
            ApiException<ApiErrorResponse> ex = await Assert.ThrowsAsync<ApiException<ApiErrorResponse>>(() => app.Client.GetAsync(404));
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
            Assert.NotNull(ex.ApiError);
        }

        [Fact]
        public async Task SingleCall_Streams_UploadAndDownload()
        {
            await using TestApp app = await TestApp.StartAsync();
            Assert.Equal(100_000, await app.Client.UploadAsync("f 1", new MemoryStream(new byte[100_000])));
            await using Stream stream = await app.Client.DownloadAsync("dir/a b.txt", 10);
            using StreamReader reader = new(stream);
            Assert.Equal("dir/a b.txt:" + new string('\0', 10), await reader.ReadToEndAsync());
        }

        [Fact]
        public async Task UserWrittenMethod_IsKept()
        {
            await using TestApp app = await TestApp.StartAsync();
            Assert.Equal("ABC", await app.Client.EchoAsync("abc"));
        }

        [Fact]
        public async Task TypedBatch_Json_Void_Stream_AndErrorItem()
        {
            await using TestApp app = await TestApp.StartAsync();
            ItemClientBatch batch = app.Client.Batch();
            BatchStreamHandle download = batch.Download("x/y", 50_000);
            BatchResultHandle<ItemDto> get = batch.Get(1);
            BatchVoidResultHandle delete = batch.Delete(2);
            BatchResultHandle<ItemDto> missing = batch.Get(404);
            BatchResultHandle<long> upload = batch.Upload("u", new MemoryStream(new byte[70_000]));
            BatchResultHandle<int> total = batch.Total();
            BatchResultHandle<string> search = batch.Search("n", [3], null, "t");

            await using BatchResult result = await batch.SendAsync();

            // JSON parts (the upload result included) arrive before the download: all readable now, in any order.
            Assert.Equal(70_000, upload.GetResult());
            Assert.Equal("n|3||t", search.GetResult());
            Assert.Equal("item1", get.GetResult().Name);
            delete.GetResult();
            Assert.Equal(42, total.GetResult());
            ApiException<ApiErrorResponse> ex = Assert.Throws<ApiException<ApiErrorResponse>>(() => missing.GetResult());
            Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);

            await using Stream stream = await download.OpenAsync();
            MemoryStream copy = new();
            await stream.CopyToAsync(copy);
            Assert.Equal("x/y:".Length + 50_000, copy.Length);
        }

        [Fact]
        public async Task TypedBatch_SkipStreamItem()
        {
            await using TestApp app = await TestApp.StartAsync();
            ItemClientBatch batch = app.Client.Batch();
            BatchStreamHandle skipped = batch.Download("a", 200_000);
            BatchStreamHandle read = batch.Download("b", 5);
            skipped.Skip();
            await using BatchResult result = await batch.SendAsync();
            await using Stream stream = await read.OpenAsync();
            using StreamReader reader = new(stream);
            Assert.StartsWith("b:", await reader.ReadToEndAsync());
        }

        [Fact]
        public async Task TypedBatch_KeepsGenericAdd()
        {
            await using TestApp app = await TestApp.StartAsync();
            ItemClientBatch batch = app.Client.Batch();
            BatchResultHandle<string> custom = batch.Add(app.Client.CreateRequest().WithUrlGet("api/items/search?name=q").WithHeader("X-Tenant", "hand")).As<string>();
            BatchResultHandle<int> total = batch.Total();
            await using BatchResult result = await batch.SendAsync();
            Assert.Equal("q|||hand", custom.GetResult());
            Assert.Equal(42, total.GetResult());
        }
    }
}
