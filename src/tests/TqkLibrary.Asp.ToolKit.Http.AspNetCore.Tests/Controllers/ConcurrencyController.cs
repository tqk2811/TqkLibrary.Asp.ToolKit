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
