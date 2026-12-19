using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Controllers
{
    // No route or Http* attribute: AddApiContracts() copies them from the contract.
    [ApiController]
    public sealed class ItemController : ControllerBase, IItemContract
    {
        public Task<ItemDto> GetAsync(int id, CancellationToken cancellationToken = default)
        {
            if (id == 404) throw ApiErrorException.NotFound();
            return Task.FromResult(new ItemDto { Id = id, Name = "item" + id });
        }

        public Task<string> SearchAsync(string? name, int[]? ids, IEnumerable<string>? tags, string? tenant)
            => Task.FromResult($"{name}|{string.Join(",", ids ?? [])}|{string.Join(",", tags ?? [])}|{tenant}");

        public Task<ItemDto> CreateAsync(ItemDto item) => Task.FromResult(new ItemDto { Id = 7, Name = item.Name });

        public Task DeleteAsync(int id) => Task.CompletedTask;

        public Task<int> TotalAsync() => Task.FromResult(42);

        public Task<Stream> DownloadAsync(string path, int size)
        {
            byte[] prefix = System.Text.Encoding.UTF8.GetBytes(path + ":");
            byte[] data = new byte[prefix.Length + size];
            prefix.CopyTo(data, 0);
            return Task.FromResult<Stream>(new MemoryStream(data));
        }

        public async Task<long> UploadAsync(string name, Stream content)
        {
            byte[] buffer = new byte[8192];
            long total = 0;
            int read;
            while ((read = await content.ReadAsync(buffer)) > 0) total += read;
            return total;
        }

        public Task<string> EchoAsync(string text) => Task.FromResult(text);
    }
}
