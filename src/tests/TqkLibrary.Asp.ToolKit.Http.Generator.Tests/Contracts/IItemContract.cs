using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Contracts
{
    [ApiRoute("api/items")]
    public interface IItemContract
    {
        [ApiGet("{id}")]
        Task<ItemDto> GetAsync(int id, CancellationToken cancellationToken = default);

        [ApiGet("search")]
        Task<string> SearchAsync(string? name, int[]? ids, IEnumerable<string>? tags, [ApiFromHeader("X-Tenant")] string? tenant);

        [ApiPost]
        [ApiStatusCode(201)]
        Task<ItemDto> CreateAsync(ItemDto item);

        [ApiDelete("{id}")]
        [ApiStatusCode(204)]
        Task DeleteAsync(int id);

        [ApiGet("count")]
        Task<int> CountAsync();

        [ApiGet("files/{*path}")]
        Task<Stream> DownloadAsync(string path, int size);

        [ApiPost("upload/{name}")]
        Task<long> UploadAsync(string name, Stream content);

        [ApiGet("echo/{text}")]
        Task<string> EchoAsync(string text);
    }
}
