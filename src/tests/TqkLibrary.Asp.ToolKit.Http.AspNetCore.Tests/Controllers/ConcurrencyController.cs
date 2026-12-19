using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    // Plain attribute-routed controller, only loaded by the batch concurrency tests.
    [ApiController]
    [Route("api/concurrency")]
    public sealed class ConcurrencyController : ControllerBase
    {
        readonly ConcurrencyProbe _probe;

        public ConcurrencyController(ConcurrencyProbe probe) => _probe = probe;

        [HttpGet("rendezvous")]
        public Task<bool> Rendezvous() => _probe.RendezvousAsync();

        [HttpGet("work")]
        public async Task<string> Work(string name, int delay = 50)
        {
            using (_probe.Enter(name)) await Task.Delay(delay);
            return name;
        }

        [HttpGet("download")]
        public async Task Download(string name, int size = 1000)
        {
            using IDisposable _ = _probe.Enter(name);
            Response.ContentType = "application/octet-stream";
            await Response.Body.WriteAsync(new byte[size]);
        }

        [HttpGet("slow-download")]
        public async Task SlowDownload(int chunks, int delay)
        {
            Response.ContentType = "application/octet-stream";
            for (int i = 0; i < chunks; i++)
            {
                await Response.Body.WriteAsync(new byte[1000]);
                await Task.Delay(delay);
            }
        }

        [HttpGet("download-status")]
        public async Task DownloadStatus(int status)
        {
            Response.StatusCode = status;
            Response.ContentType = "application/octet-stream";
            await Response.Body.WriteAsync(new byte[100]);
        }

        [HttpGet("wait-signal")]
        public async Task<string> WaitSignal(string name) => await _probe.WaitSignalAsync(name) ? name : "timeout";

        // Starts its (non JSON) response before reading its request body.
        [HttpPost("answer-then-read")]
        public async Task AnswerThenRead()
        {
            Response.ContentType = "text/plain";
            await Response.WriteAsync("started;");
            await Response.Body.FlushAsync();
            byte[] buffer = new byte[8192];
            long total = 0;
            int read;
            while ((read = await Request.Body.ReadAsync(buffer)) > 0) total += read;
            await Response.WriteAsync(total.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        [HttpGet("fail-before-body")]
        public async Task FailBeforeBody()
        {
            Response.ContentType = "application/octet-stream";
            await Task.Yield();
            throw new InvalidOperationException("boom");
        }

        [HttpPost("upload")]
        public async Task<long> Upload(string name)
        {
            using IDisposable _ = _probe.Enter(name);
            byte[] buffer = new byte[8192];
            long total = 0;
            int read;
            while ((read = await Request.Body.ReadAsync(buffer)) > 0) total += read;
            return total;
        }
    }
}
