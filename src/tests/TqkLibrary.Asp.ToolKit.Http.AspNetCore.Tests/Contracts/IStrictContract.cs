using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts
{
    /// <summary>Contract of the controllers that repeat (or contradict) its routing.</summary>
    [ApiRoute("api/strict")]
    public interface IStrictContract
    {
        [ApiGet("{id}")]
        Task<string> GetAsync(int id, [ApiFromHeader("X-Tenant")] string? tenant);

        [ApiPost("items")]
        [ApiStatusCode(201)]
        Task<string> CreateAsync(CreateProductRequest request);

        [ApiGet("search")]
        Task<string> SearchAsync([ApiFromQuery("q")] string? query);
    }
}
