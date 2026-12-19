using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.Http.Batch.Wire;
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
        public async Task WireOrder_DownloadsAfterFinishedParts()
        {
            // Add order 1 upload, 2 JSON, 3 download, 4 JSON; the client sends 2, 3, 4, 1 (uploads last).
            await using TestApp app = await StartAsync();
            Dictionary<string, string> ids = new() { ["1"] = "2", ["2"] = "3", ["3"] = "4", ["4"] = "1" };
            var items = await BatchTests.SendRawWireAsync(app,
                Get("/api/concurrency/work?name=j2"),
                Get("/api/concurrency/download?name=d3&size=200000"),
                Get("/api/concurrency/work?name=j4"),
                Upload("u1", 100_000));
            // Send position -> Add id. Finished parts are written as they finish (in no given order); the held
            // download is streamed once every item finished or is held.
            Assert.Equal(new[] { "1", "2", "3", "4" }, items.Select(x => ids[x.Id]).Order().ToArray());
            Assert.Equal("3", ids[items[^1].Id]);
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
            // The JSON parts come in the order they finished, the held download after them.
            Assert.Equal(new[] { "2", "3" }, items.Take(2).Select(x => x.Id).Order().ToArray());
            Assert.Equal("1", items[2].Id);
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

        [Fact]
        public async Task HeldStream_TimeoutCountsOnlyStalls()
        {
            // Each download streams for about 600 ms; the second one waits that long at its gate while the first
            // streams, which is progress, not a stall.
            await using TestApp app = await StartAsync(o => o.PendingStreamTimeout = TimeSpan.FromMilliseconds(300));
            var items = await BatchTests.SendRawAsync(app,
                Get("/api/concurrency/slow-download?chunks=6&delay=100"),
                Get("/api/concurrency/slow-download?chunks=6&delay=100"));
            Assert.All(items, x => Assert.Equal(200, x.Status));
            Assert.All(items, x => Assert.Equal(6000, x.Body.Length));
        }

        [Fact]
        public async Task UploadAnsweringBeforeReadingBody_ReadsWholeBody()
        {
            await using TestApp app = await StartAsync();
            var items = await BatchTests.SendRawAsync(app,
                "POST /api/concurrency/answer-then-read HTTP/1.1\r\nContent-Type: application/octet-stream\r\n\r\n" + new string('x', 200_000),
                Get("/api/concurrency/work?name=j2"));
            Assert.Equal(200, items[0].Status);
            Assert.Equal("started;200000", items[0].Body);
            Assert.Equal(200, items[1].Status);
            Assert.Contains("j2", items[1].Body);
        }

        [Fact]
        public async Task FinishedJsonPart_IsWrittenWhileOtherItemsRun()
        {
            await using TestApp app = await StartAsync();
            using HttpClient client = app.CreateClient();
            using HttpRequestMessage request = new(HttpMethod.Post, "api/$batch")
            {
                Content = BatchTests.RawContent(Get("/api/concurrency/work?name=j1"), Get("/api/concurrency/wait-signal?name=s1")),
            };
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            MultipartMixedReader reader = new(await response.Content.ReadAsStreamAsync(), MultipartMixedWriter.GetBoundary(response.Content.Headers.ContentType!.ToString()));
            MultipartMixedSection first = (await reader.ReadNextSectionAsync())!;
            Assert.Equal("1", first.ContentId);
            // Item 2 waits until the client got item 1: a batch that writes only at the end would time it out.
            app.Services.GetRequiredService<ConcurrencyProbe>().SetSignal("s1");
            MultipartMixedSection second = (await reader.ReadNextSectionAsync())!;
            Assert.Equal("2", second.ContentId);
            await ApplicationHttpReader.ReadHeadAsync(second.Body);
            using StreamReader body = new(second.Body);
            Assert.Contains("s1", await body.ReadToEndAsync());
        }

        [Fact]
        public async Task StopOnError_HeldErrorStream_SkipsLaterItems()
        {
            await using TestApp app = await StartAsync(o =>
            {
                o.ContinueOnError = false;
                o.MaxConcurrency = 1;
            });
            var items = await BatchTests.SendRawAsync(app,
                Get("/api/concurrency/download-status?status=404"),
                Get("/api/concurrency/work?name=j2"));
            Assert.Equal(404, items[0].Status);
            Assert.Equal(424, items[1].Status);
            Assert.Contains(ApiErrorCodes.BatchItemSkipped, items[1].Body);
            Assert.DoesNotContain("j2", app.Services.GetRequiredService<ConcurrencyProbe>().Started);
        }

        [Fact]
        public async Task MaxPendingStreams_IsHardBound()
        {
            // Items running or held never exceed MaxPendingStreams, so no more than that can wait at the gate.
            await using TestApp app = await StartAsync(o =>
            {
                o.MaxPendingStreams = 1;
                o.MaxConcurrency = 4;
            });
            var items = await BatchTests.SendRawAsync(app,
                Get("/api/concurrency/download?name=d1&delay=200"),
                Get("/api/concurrency/download?name=d2&delay=200"),
                Get("/api/concurrency/download?name=d3&delay=200"));
            Assert.All(items, x => Assert.Equal(200, x.Status));
            Assert.Equal(1, app.Services.GetRequiredService<ConcurrencyProbe>().MaxRunning);
        }

        [Fact]
        public async Task BrokenBodyWhileReadingItem_BatchLevelError()
        {
            string head = "--b1\r\nContent-Type: application/http; msgtype=request\r\nContent-ID: <1>\r\n\r\n"
                + "POST /api/concurrency/upload?name=u1 HTTP/1.1\r\nContent-Type: application/octet-stream\r\n\r\n";
            await using TestApp app = await TestApp.StartAsync(null,
                builder => builder.Use((context, next) =>
                {
                    context.Request.Body = new FailingStream(context.Request.Body, head.Length + 100);
                    return next(context);
                }),
                typeof(ConcurrencyController));
            ByteArrayContent content = new(System.Text.Encoding.ASCII.GetBytes(head + new string('x', 10_000) + "\r\n--b1--\r\n"));
            content.Headers.TryAddWithoutValidation("Content-Type", "multipart/mixed; boundary=b1");
            using HttpClient client = app.CreateClient();
            using HttpResponseMessage response = await client.PostAsync("api/$batch", content);
            Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(ApiErrorCodes.ValidationFailed, await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task HttpContextAccessor_OfBatchRequestKeptAfterItems()
        {
            TaskCompletionSource<bool> seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            await using TestApp app = await TestApp.StartAsync(null,
                builder => builder.Use(async (context, next) =>
                {
                    await next(context);
                    seen.TrySetResult(context.RequestServices.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>().HttpContext is not null);
                }),
                typeof(ConcurrencyController));
            var items = await BatchTests.SendRawAsync(app, Get("/api/concurrency/work?name=j1"), Get("/api/concurrency/work?name=j2"));
            Assert.All(items, x => Assert.Equal(200, x.Status));
            Assert.True(await seen.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        }

        /// <summary>Passes <c>limit</c> bytes of the inner stream, then fails like a broken connection.</summary>
        sealed class FailingStream : Stream
        {
            readonly Stream _inner;
            long _left;

            public FailingStream(Stream inner, long limit)
            {
                _inner = inner;
                _left = limit;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_left <= 0) throw new IOException("Generated connection failure.");
                int read = await _inner.ReadAsync(buffer.Slice(0, (int)Math.Min(buffer.Length, _left)), cancellationToken);
                _left -= read;
                return read;
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }
}
