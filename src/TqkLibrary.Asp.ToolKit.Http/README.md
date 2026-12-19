# TqkLibrary.Asp.ToolKit.Http

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http/README-vi.md)

HTTP API client for the `TqkLibrary.Asp.ToolKit.ViewModels` envelope (replaces the external `TqkLibrary.Http`).

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Http
```

## Usage

```csharp
public sealed class ProductApi(HttpClient httpClient) : BaseApi(httpClient)
{
    public Task<ProductDto> GetAsync(int id, CancellationToken ct = default)
        => Build().WithUrlGet($"api/products/{id}").ExecuteApiAsync<ProductDto>(ct);
}

try { var product = await api.GetAsync(1); }
catch (ApiException ex) when (ex.ApiError?.Code == "PRODUCT_NOT_FOUND") { /* ex.RequestId */ }
```

- `BaseApi`: `Build()` / public `CreateRequest()`, `SetBearerToken`, JSON settings (default camelCase, nulls ignored).
- `RequestBuilder`: `WithUrlGet/WithUrl/WithUrlPostJson/WithJsonBody/WithHeader...`, `ExecuteAsync<T>`; `UrlBuilder` for queries.
- `Extensions.RequestBuilderApiExtensions`: `ExecuteApiAsync<T>` (returns `data`), `ExecuteApiResponseAsync<T>` (envelope), `ExecuteApiVoidAsync`.
- `ApiException` / `ApiException<T>`: status, request, raw body; `ApiError` and `RequestId` when the body is an `ApiErrorResponse` (`RequestId` falls back to `X-Request-Id`).
- `CookieHandler`, `RedirectHandler`, `ToFormUrlEncodedContent()`, `GetRetryAfter()`.

### Batch

```csharp
BatchBuilder batch = api.Batch();                      // POST api/$batch (BaseApi.BatchPath)
var product = batch.Add(api.CreateRequest().WithUrlGet("api/products/1")).As<ProductDto>();
var deleted = batch.Add(api.CreateRequest().WithUrl("api/products/2", HttpMethod.Delete)).AsVoid();
await batch.SendAsync(ct);                             // batch-level error throws here
ProductDto p = product.GetResult();                    // item error throws ApiException here
deleted.GetResult();
```

Only JSON requests can be batched: a non-JSON body (file, form, stream) throws on `Add`, and `As<Stream>()` /
`As<byte[]>()` throw `NotSupportedException`. The server runs items in order and does not roll back.
`RequestBuilder.ToBatchItem(id)` exports a request as a `BatchRequestItem` without sending it.

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Design (Vietnamese): [ContractHttpDesign-vi.md](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/Docs/designs/ContractHttpDesign-vi.md)
