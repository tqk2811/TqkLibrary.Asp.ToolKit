using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts
{
    [ApiRoute("api/products")]
    public interface IProductContract
    {
        [ApiGet("{id}")]
        Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken);

        [ApiPost]
        [ApiStatusCode(201)]
        Task<ProductDto> CreateAsync(CreateProductRequest request);

        [ApiDelete("{id}")]
        [ApiStatusCode(204)]
        Task DeleteAsync(int id);

        [ApiGet("search")]
        Task<string> SearchAsync(string? name, [ApiFromHeader("X-Tenant")] string? tenant);

        [ApiGet("secret")]
        Task<string> SecretAsync();

        [ApiGet("scope")]
        Task<int> ScopeAsync();

        [ApiGet("request-id")]
        Task<string> RequestIdAsync();
    }
}
