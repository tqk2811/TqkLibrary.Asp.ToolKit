using Microsoft.Extensions.DependencyInjection;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.ViewModels;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests
{
    public class BatchConcurrencyTests
    {
        static Task<TestApp> StartAsync(Action<Options.TqkBatchOptions>? configure = null)
            => TestApp.StartAsync(configure, typeof(ConcurrencyController));

        static string Get(string target) => $"GET {target} HTTP/1.1\r\n\r\n";

        static string Upload(string name, int size)
            => $"POST /api/concurrency/upload?name={name} HTTP/1.1\r\nContent-Type: application/octet-stream\r\n\r\n" + new string('x', size);

        [Fact]
        public async Task Items_RunConcurrently()
        {
            await using TestApp app = await StartAsync();
            // Each item waits for the other: run one after another, both would time out.
            var items = await BatchTests.SendRawAsync(app, Get("/api/concurrency/rendezvous"), Get("/api/concurrency/rendezvous"));
            Assert.All(items, x => Assert.Contains("true", x.Body));
        }

        [Fact]
        public async Task MaxConcurrency_Respected()
        {
            await using TestApp app = await StartAsync(o => o.MaxConcurrency = 2);
            var items = await BatchTests.SendRawAsync(app, Enumerable.Range(1, 6).Select(i => Get($"/api/concurrency/work?name=w{i}&delay=100")).ToArray());
            Assert.All(items, x => Assert.Equal(200, x.Status));
            Assert.Equal(2, app.Services.GetRequiredService<ConcurrencyProbe>().MaxRunning);
        }

        [Fact]
        public async Task WireOrder_BufferedPartsFirstThenDownloads()
        {
            // Add order 1 upload, 2 JSON, 3 download, 4 JSON; the client sends 2, 3, 4, 1 (uploads last).
            await using TestApp app = await StartAsync();
            Dictionary<string, string> ids = new() { ["1"] = "2", ["2"] = "3", ["3"] = "4", ["4"] = "1" };
            var items = await BatchTests.SendRawWireAsync(app,
                Get("/api/concurrency/work?name=j2"),
                Get("/api/concurrency/download?name=d3&size=200000"),
                Get("/api/concurrency/work?name=j4"),
                Upload("u1", 100_000));
            // Send position -> Add id.
            Assert.Equal(new[] { "2", "4", "1", "3" }, items.Select(x => ids[x.Id]).ToArray());
            Assert.All(items, x => Assert.Equal(200, x.Status));
            Assert.Equal(200_000, items.Single(x => ids[x.Id] == "3").Body.Length);
            Assert.Contains("100000", items.Single(x => ids[x.Id] == "1").Body);
        }

        [Fact]
        public async Task DownloadFirst_DoesNotBlockJsonItems()
        {
            await using TestApp app = await StartAsync();
            var items = await BatchTests.SendRawWireAsync(app,
                Get("/api/concurrency/download?name=d1&size=500000"),
                Get("/api/concurrency/work?name=j2"),
                Get("/api/concurrency/work?name=j3"));
            Assert.Equal(new[] { "2", "3", "1" }, items.Select(x => x.Id).ToArray());
        }

        [Fact]
        public async Task MaxPendingStreams_FlushesBeforeStartingMore()
        {
            await using TestApp app = await StartAsync(o =>
            {
                o.MaxPendingStreams = 1;
                o.MaxConcurrency = 1;
            });
            var items = await BatchTests.SendRawWireAsync(app,
                Get("/api/concurrency/download?name=d1"),
                Get("/api/concurrency/download?name=d2"),
                Get("/api/concurrency/work?name=j3"));
            List<string> order = items.Select(x => x.Id).ToList();
            Assert.All(items, x => Assert.Equal(200, x.Status));
            // d2 starts only after held d1 was streamed, so d1 is written before d2 and before j3.
            Assert.True(order.IndexOf("1") < order.IndexOf("2"));
            Assert.True(order.IndexOf("1") < order.IndexOf("3"));
            Assert.Equal(new[] { "d1", "d2", "j3" }, app.Services.GetRequiredService<ConcurrencyProbe>().Started);
        }

        [Fact]
        public async Task HeldTooLong_FailsWithTimeoutPart()
        {
            await using TestApp app = await StartAsync(o => o.PendingStreamTimeout = TimeSpan.FromMilliseconds(200));
            var items = await BatchTests.SendRawAsync(app,
                Get("/api/concurrency/download?name=d1"),
                Get("/api/concurrency/work?name=slow&delay=1500"));
            Assert.Equal(504, items[0].Status);
            Assert.Contains(ApiErrorCodes.InternalError, items[0].Body);
            Assert.Equal(200, items[1].Status);
        }

        [Fact]
        public async Task StreamItemFailingBeforeBody_GetsErrorPart()
        {
            await using TestApp app = await StartAsync();
            var items = await BatchTests.SendRawAsync(app,
                Get("/api/concurrency/fail-before-body"),
                Get("/api/concurrency/download?name=d2&size=10"));
            Assert.Equal(500, items[0].Status);
            Assert.Contains(ApiErrorCodes.InternalError, items[0].Body);
            Assert.Equal(200, items[1].Status);
            Assert.Equal(10, items[1].Body.Length);
        }
    }
}
