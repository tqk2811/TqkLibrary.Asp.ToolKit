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
    }
}
