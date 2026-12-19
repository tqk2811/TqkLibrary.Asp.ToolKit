using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    // Plain attribute-routed controller (no contract), only loaded by batch tests that send raw parts.
    [ApiController]
    [Route("api/echo")]
    public sealed class EchoController : ControllerBase
    {
        [HttpGet("headers")]
        public string Headers()
            => string.Join(";", new[] { "Host", "Connection", "Expect", "Upgrade", "Proxy-Authorization", "Accept-Language", "X-Part" }
                .Select(x => x + "=" + Request.Headers[x].ToString()));

        [HttpPost("small")]
        [RequestSizeLimit(10)]
        public async Task<long> Small()
        {
            MemoryStream body = new();
            await Request.Body.CopyToAsync(body);
            return body.Length;
        }

        [HttpPost("sync")]
        public string Sync()
        {
            HttpContext.Features.Get<IHttpBodyControlFeature>()!.AllowSynchronousIO = true;
            using StreamReader reader = new(Request.Body);
            return reader.ReadToEnd();
        }

        [HttpGet("wrong-length")]
        public async Task WrongLength()
        {
            Response.ContentType = "text/plain";
            Response.ContentLength = 2;
            await Response.WriteAsync("abcd");
        }
    }
}
