# TqkLibrary.Asp.ToolKit.Http.AspNetCore

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http.AspNetCore/README-vi.md)

ASP.NET Core server side of [Contracts](../TqkLibrary.Asp.ToolKit.Contracts/README.md) and of the batch client of
[Http](../TqkLibrary.Asp.ToolKit.Http/README.md):

- `AddApiContracts()`: controllers implementing a contract interface take route, HTTP method, bindings and success
  status from it.
- `UseTqkBatch()`: the `multipart/mixed` batch endpoint (`BatchBuilder` on the client).

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Http.AspNetCore
```

## Contract controllers

```csharp
builder.Services.AddControllers()
    .AddTqkApiEnvelope()   // ViewModels.AspNetCore
    .AddApiContracts();

[ApiController]
public sealed class ProductController : ControllerBase, IProductApi
{
    public Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken) => ...; // no [Route]/[HttpGet] needed
}
```

- The contract owns the full route (a controller level `[Route]` is not prefixed), the HTTP method, the binding source
  of every parameter (`[FromRoute]`/`[FromQuery]`/`[FromBody]`/`[FromHeader(Name)]` equivalents) and
  `[ApiStatusCode]` (a `ProducesResponseType` plus the returned status; 204 drops the body).
- A `Stream` body parameter is bound to the raw request body (no formatter, no buffering).
- An action that keeps its own route or `Http*` attribute must match the contract, otherwise startup throws
  `InvalidOperationException`. Other attributes (`[Authorize]`, filters) still apply.
- Implement contract methods as public methods (explicit interface implementations are not MVC actions).
- Controllers that implement no contract are untouched.

## Batch endpoint

```csharp
app.UseTqkRequestId();
app.UseTqkBatch("/api/$batch", o => o.MaxItems = 50);
app.UseTqkApiExceptionWrapper();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
```

Each item runs through everything added **after** `UseTqkBatch`, in received order, one at a time:

- own `HttpContext`: method, path, query and headers from the part; inherited batch headers
  (`TqkBatchOptions.InheritedHeaders`, default `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`;
  a part header of the same name wins); body = the part stream, forward-only, never buffered;
- own DI scope (disposed after the item), own `Items`, request id `<batchId>:<itemId>` (`GetRequestId()`,
  `TraceIdentifier`, `X-Request-Id` of the part); connection, TLS and `RequestAborted` are shared;
- authentication runs again per item from the inherited headers; `User` starts as the batch user;
- the response is written to the batch output as the item writes it (part head on the first write, then the body,
  flushed); the unread rest of an upload is skipped before the next part.

Call `UseRouting`/`UseAuthentication`/`UseAuthorization` explicitly after `UseTqkBatch`: when omitted,
`WebApplication` adds them at the start of the pipeline, before the batch, and items would not be routed.

Errors:

| Case | Result |
| --- | --- |
| not POST / not `multipart/mixed` / broken body before any output | 405 / 415 / 400 `VALIDATION_FAILED` for the whole batch |
| item past `MaxItems` (default 20) | that item 413 `BATCH_TOO_LARGE` (items are streamed, so earlier items already ran) |
| item body over `MaxPartBodySize` (default 30 MiB, null = none) | that item 413 `BATCH_TOO_LARGE` |
| item path is the batch path | 400 `BATCH_NESTED_NOT_ALLOWED` |
| item path not under `AllowedPathPrefixes` (default `api/`, empty = all) | 403 `BATCH_PATH_NOT_ALLOWED` |
| `X-Batch-Continue-On-Error: false` (or `ContinueOnError = false`) after an item with status >= 400 | the rest 424 `BATCH_ITEM_SKIPPED` |
| unhandled exception before the item wrote anything | 500 `INTERNAL_ERROR` envelope for that item |
| failure after the item started writing | connection aborted (the client fails that item and every later one) |

Items are not atomic: an item that ran is not rolled back when a later one fails.

`MaxRequestBodySize` raises the server request limit for the batch request only (Kestrel and IIS default to about
30 MB per request, the whole batch included).

### Hosting notes

- The batch response disables response buffering and sets `Content-Encoding: identity` and `X-Accel-Buffering: no`,
  so compression middleware and nginx do not hold it back.
- IIS: dynamic compression buffers responses; exclude `multipart/mixed` (or the batch path) from it. Out-of-process
  ANCM talks HTTP/1.1 to Kestrel, which is fine for the batch. IIS has no h2c: plain `http://` is always HTTP/1.1.
- Cloudflare: request bodies are limited to 100 MB (plan dependent) and the origin must send the first byte within
  about 100 s; a batch whose first item is slow or whose uploads are large can hit those limits.
