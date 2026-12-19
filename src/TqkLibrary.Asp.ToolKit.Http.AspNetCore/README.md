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
- A controller may repeat what the contract says but may not contradict it (rule decided 2026-12-19). Startup throws
  `ApiContractException` listing every mismatch (controller, action, interface member, contract value vs controller
  value), and the analyzer bundled in this package reports the same at build time:

  | Id | Mismatch |
  | --- | --- |
  | `TQKASP001` | controller `[Route]` not equal to the contract `[ApiRoute]` prefix (a contract without prefix allows no controller `[Route]`; a controller implementing several contracts can only keep a `[Route]` equal to all of them, so drop it) |
  | `TQKASP002` | action `[Route]` / `[HttpGet("..")]` / `[AcceptVerbs(Route = ..)]` template, combined with the controller `[Route]`, not equal to the contract route |
  | `TQKASP003` | `[HttpGet]`/`[HttpPost]`/.../`[AcceptVerbs]` declaring any method other than the contract method |
  | `TQKASP004` | `[FromRoute]`/`[FromQuery]`/`[FromBody]`/`[FromHeader]`/`[FromForm]`/`[FromServices]` source different from the contract source (explicit `[ApiFrom*]` or inferred by `ApiBindingRules`) |
  | `TQKASP005` | `Name` of `[FromQuery]`/`[FromRoute]`/`[FromHeader]` not equal to the contract name (case-insensitive) |
  | `TQKASP006` | a 2xx `[ProducesResponseType]` other than `[ApiStatusCode]` (200 by default); non-2xx codes and the response type are not checked |

  Templates compare case-insensitively without leading/trailing `/`; route tokens such as `[controller]` are not
  expanded (they count as a mismatch). Parameters the contract ignores (`CancellationToken`) are not checked. Other
  attributes (`[Authorize]`, filters) are untouched and still apply.
- Implement contract methods as public methods (explicit interface implementations are not MVC actions).
- Controllers that implement no contract are untouched (neither checked nor changed).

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

Items are **independent**: the batch gives no order or dependency between them. The middleware runs them
**concurrently** (up to `MaxConcurrency`, default 8) through everything added **after** `UseTqkBatch`; running them
one by one in some order is not a contract. Dependent operations (upload, then attach metadata) must be separate
requests. Each item gets:

- own `HttpContext`: method, path, query and headers from the part; inherited batch headers
  (`TqkBatchOptions.InheritedHeaders`, default `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`;
  a part header of the same name wins, except `Host` and hop-by-hop headers, which a part cannot set);
- own DI scope (disposed after the item), own `Items`, own `IHttpBodyControlFeature` (starts with the batch value),
  own `IHttpRequestLifetimeFeature` (`RequestAborted` fires when the batch is aborted), request id
  `<batchId>:<itemId>` (`GetRequestId()`, `TraceIdentifier`, `X-Request-Id` of the part); connection and TLS
  features are shared;
- authentication runs again per item from the inherited headers; `User` starts as the batch user.

Request bodies: a part body up to `MaxBufferedRequestSize` (default 64 KiB) is buffered (in a buffer sized by its
`Content-Length`, or grown as it is read) and its item starts right away while the next parts are read. A longer body is an **upload**: the item reads it from the connection and the
next part is read only after it was consumed, so uploads run one after another on the wire (the client sends them
last).

Responses: a JSON response (`application/json`, `application/problem+json`, `+json`) or one without a body is
buffered (up to `MaxBufferedResponseSize`, default 1 MiB). Any other response (a download), or a JSON body growing
past the limit, **waits at a gate** on its first body write: nothing of it is buffered. A writer beside the read
loop writes each buffered part as soon as its item finished and no item is streaming, so finished parts go out while
other items still run (in no given order: match parts by `Content-ID`). Held items are released one at a time, each
streaming its part directly; by default once every item finished or is held (so downloads usually come last).
Example: request parts 2 (JSON), 3 (download), 4 (JSON), 1 (upload) → response 2, 4, 1 in the order they finished,
then 3.

- An upload that starts its response before it read its whole body is not held: it is the only reader of the batch
  body at that time, so it is streamed at once (after the parts already finished) and keeps reading its body.
- `MaxPendingStreams` (default 8): a hard bound on items in flight (running, held or streaming), so also on held
  items. The next item starts only while fewer are in flight; meanwhile the batch streams a held item to make room.
  A value below `MaxConcurrency` also lowers how many items run at once.
- `PendingStreamTimeout` (default 30 s, `Timeout.InfiniteTimeSpan` = none): how long a held item may wait while the
  batch makes no progress. Each written part and each released item that ended give every held item the full time
  again, and the time is paused while another item streams. Past it the item fails with a 504 `INTERNAL_ERROR` part
  (nothing of it was written yet).
- With `ContinueOnError = false`, an item held at its gate with status >= 400 stops the batch right away: items not
  started yet are skipped.
- A held item keeps its DI scope, and whatever it holds (locks, transactions, open files), until it is released and
  done: do not hold locks across the first body write of a download, or another item of the same batch waiting for
  that lock delays the whole batch until the timeout.

Call `UseRouting`/`UseAuthentication`/`UseAuthorization` explicitly after `UseTqkBatch`: when omitted,
`WebApplication` adds them at the start of the pipeline, before the batch, and items would not be routed.

Middlewares added **before** `UseTqkBatch` (rate limiting, CORS, request logging, ...) run **once per batch**, not
per item: a rate limiter there counts a batch of 20 items as one request. Put per-request policies after
`UseTqkBatch` if they must apply to each item. When routing or authentication already ran on the batch request,
the middleware logs a warning once.

### One identity per batch

Every item runs as the batch caller. `Authorization` and `Cookie` are always inherited from the batch request, even
when removed from `InheritedHeaders` (the other entries are free to change), and a part that carries its own
`Authorization` or `Cookie` fails with 400 `VALIDATION_FAILED` ("batch items share the identity of the batch
request"). The client never copies these headers into parts and throws at `Add` when a request has an
`Authorization`/`Cookie` different from the batch's own. Send one batch per user.

### Defaults

All configurable through `TqkBatchOptions`: `InheritedHeaders` = `Authorization`, `Cookie` (always) +
`Accept-Language`, `Accept`, `User-Agent`; `MaxPartBodySize` = 30 MiB; `MaxItems` = 20; `AllowedPathPrefixes` =
`api/` (matched on a segment boundary: `api` allows `api` and `api/...`, not `apix`); `MaxConcurrency` = 8;
`MaxPendingStreams` = 8; `PendingStreamTimeout` = 30 s; `MaxBufferedRequestSize` = 64 KiB;
`MaxBufferedResponseSize` = 1 MiB.

### Caveats

- Held downloads are streamed once every item finished or is held (or to make room under `MaxPendingStreams`): a
  slow JSON item delays the downloads, and a download the client reads slowly delays every part after it.
- Items share the connection level features (`IConnectionItemsFeature` included): code touching them from several
  items must be thread-safe.
- Once the batch response has started (first item head written), the outer status is always 200; failures are per
  item, or the connection is aborted.
- Each item has its own `IHttpMaxRequestBodySizeFeature` starting at `MaxPartBodySize`, so `[RequestSizeLimit]` and
  `[DisableRequestSizeLimit]` work per item; the whole batch is still bound by the server request limit.
- Synchronous body reads and writes follow the item's `AllowSynchronousIO` (starts with the batch request's value).
- Item status and headers are read-only once the item started writing, as in Kestrel. Part heads carry no
  `Content-Length`: the boundary frames the body.
- No response trailers, connection upgrades or WebSockets inside a batch.
- `IHttpContextAccessor.HttpContext` points at the item inside the item's own async flow (items run concurrently, each
  sees its own); it is cleared when the item ends, so background work an item leaves running sees null. The batch
  request keeps its own: middlewares before `UseTqkBatch` still see it after the batch. The item flow does not copy
  the batch's `AsyncLocal` values (that is how the batch context stays intact); only `Activity.Current` and the
  current cultures are carried over.
- Parser limits: part headers 100 lines / 16 KiB, `application/http` heads 100 headers / 64 KiB.

Errors:

| Case | Result |
| --- | --- |
| not POST / not `multipart/mixed` / broken body before any output (bad multipart, read error, request size limit) | 405 / 415 / 400 `VALIDATION_FAILED` for the whole batch |
| broken body after output started | connection aborted |
| item past `MaxItems` (default 20) | that item 413 `BATCH_TOO_LARGE` (items are streamed, so earlier items already ran) |
| item body over `MaxPartBodySize` (default 30 MiB, null = none) | that item 413 `BATCH_TOO_LARGE` |
| item path is the batch path | 400 `BATCH_NESTED_NOT_ALLOWED` |
| item target not a plain path (`http://...`, `//...`, `\`, `.`/`..` segments, encoded `.`, `/` or `\`) | 400 `VALIDATION_FAILED` |
| part with its own `Authorization` or `Cookie` | 400 `VALIDATION_FAILED` |
| item path not under `AllowedPathPrefixes` (default `api/`, empty = all) | 403 `BATCH_PATH_NOT_ALLOWED` |
| `X-Batch-Continue-On-Error: false` (or `ContinueOnError = false`) after an item with status >= 400 | items not started yet 424 `BATCH_ITEM_SKIPPED`; items already running finish normally |
| unhandled exception (or `HttpContext.Abort()`) before any byte of the item reached the batch response | 500 `INTERNAL_ERROR` envelope for that item |
| held download waiting `PendingStreamTimeout` with no batch progress | 504 `INTERNAL_ERROR` for that item |
| failure after the item's part reached the wire (a released download) | connection aborted (the client fails that item and every unread one) |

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
