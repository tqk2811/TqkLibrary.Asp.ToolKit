using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    // Repeats everything the contract says: allowed.
    [ApiController]
    [Route("api/strict")]
    public sealed class StrictController : ControllerBase, IStrictContract
    {
        [HttpGet("{id}")]
        public Task<string> GetAsync([FromRoute] int id, [FromHeader(Name = "x-tenant")] string? tenant) => Task.FromResult($"{id}@{tenant}");

        [HttpPost("items")]
        [ProducesResponseType(typeof(string), 201)]
        [ProducesResponseType(400)]
        public Task<string> CreateAsync([FromBody] CreateProductRequest request) => Task.FromResult(request.Name!);

        [HttpGet("/api/strict/search")]
        public Task<string> SearchAsync([FromQuery(Name = "q")] string? query) => Task.FromResult(query!);
    }

    // The controllers below are only loaded by the mismatch tests: each contradicts the contract once.

    [ApiController]
    [Route("api/other")]
    public sealed class StrictControllerRouteMismatchController : ControllerBase, IStrictContract
    {
        public Task<string> GetAsync(int id, string? tenant) => Task.FromResult("");
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }

    [ApiController]
    public sealed class StrictHttpMethodMismatchController : ControllerBase, IStrictContract
    {
        [HttpPut]
        public Task<string> GetAsync(int id, string? tenant) => Task.FromResult("");
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }

    [ApiController]
    public sealed class StrictExtraHttpMethodController : ControllerBase, IStrictContract
    {
        [AcceptVerbs("GET", "PUT")]
        public Task<string> GetAsync(int id, string? tenant) => Task.FromResult("");
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }

    [ApiController]
    public sealed class StrictBindingSourceMismatchController : ControllerBase, IStrictContract
    {
        public Task<string> GetAsync([FromQuery] int id, string? tenant) => Task.FromResult("");
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }

    [ApiController]
    public sealed class StrictBindingNameMismatchController : ControllerBase, IStrictContract
    {
        public Task<string> GetAsync(int id, [FromHeader(Name = "X-Other")] string? tenant) => Task.FromResult("");
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }

    [ApiController]
    public sealed class StrictStatusMismatchController : ControllerBase, IStrictContract
    {
        public Task<string> GetAsync(int id, string? tenant) => Task.FromResult("");
        [ProducesResponseType(typeof(string), 200)]
        public Task<string> CreateAsync(CreateProductRequest request) => Task.FromResult("");
        public Task<string> SearchAsync(string? query) => Task.FromResult("");
    }
}
