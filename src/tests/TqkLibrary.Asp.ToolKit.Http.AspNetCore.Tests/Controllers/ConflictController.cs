using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    // Only loaded by the conflict test: its own route differs from the contract.
    [ApiController]
    public sealed class ConflictController : ControllerBase, IConflictContract
    {
        [HttpGet("api/conflict/b")]
        public Task<int> GetAsync() => Task.FromResult(1);
    }
}
