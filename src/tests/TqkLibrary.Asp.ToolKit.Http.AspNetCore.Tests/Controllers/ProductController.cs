using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Contracts;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers
{
    // No route or Http* attribute: everything comes from the contract.
    [ApiController]
    public sealed class ProductController : ControllerBase, IProductContract
    {
        readonly ScopedCounter _counter;

        public ProductController(ScopedCounter counter) => _counter = counter;

        public Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken)
        {
            if (id == 404) throw ApiErrorException.NotFound();
            return Task.FromResult(new ProductDto { Id = id, Name = "p" + id });
        }

        public Task<ProductDto> CreateAsync(CreateProductRequest request)
            => Task.FromResult(new ProductDto { Id = 7, Name = request.Name! });

        public Task DeleteAsync(int id) => Task.CompletedTask;

        public Task<string> SearchAsync(string? name, string? tenant) => Task.FromResult($"{name}@{tenant}");

        [Authorize]
        public Task<string> SecretAsync() => Task.FromResult(User.Identity!.Name!);

        public Task<int> ScopeAsync() => Task.FromResult(_counter.Id);

        public Task<string> RequestIdAsync() => Task.FromResult(HttpContext.GetRequestId());
    }
}
