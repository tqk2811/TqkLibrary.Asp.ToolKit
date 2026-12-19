# TqkLibrary.Asp.ToolKit.Contracts

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Contracts/README-vi.md)

HTTP contract interfaces shared by ASP.NET Core controllers and their clients. No ASP.NET Core dependency.

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Contracts
```

## Usage

```csharp
using TqkLibrary.Asp.ToolKit.Contracts.Attributes;

[ApiRoute("api/products")]
public interface IProductApi
{
    [ApiGet("{id}")] Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken = default);
    [ApiGet] Task<List<ProductDto>> ListAsync(int page, string? search);           // query: page, search
    [ApiPost, ApiStatusCode(201)] Task<ProductDto> CreateAsync(CreateProductDto body); // body
    [ApiDelete("{id}")] Task DeleteAsync(int id, [ApiFromHeader("If-Match")] string etag);
}
```

Rules:

- Methods return `Task` or `Task<T>`; `CancellationToken` parameters are not sent.
- Default binding: name in the route template → route; complex type on POST/PUT/PATCH → body; otherwise → query.
  Override with `[ApiFromRoute]`, `[ApiFromQuery]`, `[ApiFromBody]`, `[ApiFromHeader(name?)]`. At most one body, none on GET.
- A method template starting with `/` ignores the `[ApiRoute]` prefix.
- `Task<Stream>` results (`ApiOperation.IsStreamResult`) and `Stream` body parameters (`HasStreamBody`, default body on POST/PUT/PATCH) are stream items: in a batch they move to the end and are read forward-only.

`ApiContractReader.Default.GetOperations(typeof(IProductApi))` returns the validated operations (`ApiOperation`)
and throws `ApiContractException` when a rule is broken. `ApiBindingRules` and `ApiRouteTemplate` hold the rules.

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Design (Vietnamese): [ContractHttpDesign-vi.md](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/Docs/designs/ContractHttpDesign-vi.md)
