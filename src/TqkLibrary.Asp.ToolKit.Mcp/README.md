# TqkLibrary.Asp.ToolKit.Mcp

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Mcp/README-vi.md)

Per-token tool access for an MCP server built with [ModelContextProtocol.AspNetCore](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore). The package asks the app one question: **given this token, an error or the tools it may use?** It applies the answer to both `tools/list` and `tools/call`.

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Mcp
```

## Usage

```csharp
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<OrderTools>()
    .WithTqkAccess<AppAccessProvider>();

app.MapTqkMcp("/mcp");   // instead of app.MapMcp("/mcp")
```

```csharp
public sealed class AppAccessProvider(ITokenService tokens) : IMcpAccessProvider
{
    public async ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken ct)
    {
        var owner = await tokens.FindOwnerAsync(request.Token, ct);
        if (owner is null)
            return McpAccessResult.Deny("unknown, expired or revoked token");

        // [Need] is the app's own attribute on the tool method. A tool without it stays hidden.
        var tools = request.Tools
            .Where(t => t.Metadata.OfType<NeedAttribute>().Any(n => owner.Permissions.Contains(n.Permission)))
            .Select(t => t.ProtocolTool.Name);
        return McpAccessResult.Allow(tools, [new Claim(ClaimTypes.NameIdentifier, owner.Id)]);
    }
}
```

Tools read the caller from a `ClaimsPrincipal` parameter or `HttpContext.User`. A runnable app is in [samples](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/tree/master/src/samples/TqkLibrary.Asp.ToolKit.Mcp.Sample).

## Behaviour

| Case | Client gets |
|---|---|
| No `Authorization: Bearer` header, or `Deny(error)` | 401 with `WWW-Authenticate: Bearer`; `error` goes to the log only. The app can [change this answer](#refused-tokens-and-refused-calls) |
| The provider throws or returns null | 503, logged as an error |
| Tool not in the allowed list | Hidden from `tools/list`; calling it gives the same "Unknown tool" error as a missing tool |
| Endpoint mapped with `MapMcp` by mistake | No tool is listed or callable |

- **The provider runs on every HTTP request.** The package caches nothing and stores nothing: storage, expiry, revocation, caching and rate limiting belong to the app.
- Tools served by a custom list handler are not in `request.Tools`, but they are filtered too: allow them by name.
- `tools/list` responses are marked `cacheScope: private`, because the list belongs to one token.
- The app's authentication schemes and fallback policy do not apply to the endpoint, and an MCP token opens nothing else. `RequireAuthorization` on the endpoint throws.
- In stateful mode `Allow` must include a `ClaimTypes.NameIdentifier` claim, otherwise the SDK answers 403.

## Rate limiting per token

The token is checked inside the endpoint, so middleware such as `UseRateLimiter` does not see its claims. Add `UseTqkMcpAccess` to check it earlier:

```csharp
app.UseRouting();
app.UseTqkMcpAccess();   // optional; HttpContext.User now holds the token's claims
app.UseRateLimiter();
app.MapTqkMcp("/mcp");
```

- When the app uses `UseCors`, place it after that too, or preflight requests get 401.
- It only acts on endpoints of `MapTqkMcp`, and the provider is still asked once per request. Placed before `UseRouting` it does nothing.
- If authentication middleware in between changes `HttpContext.User`, the endpoint puts the token's user back. After the request the middleware restores the user it found, so an error page does not run as the token.
- The provider runs before the rate limiter then. When finding the tools is expensive, return `McpAccessResult.Allow(ct => ..., claims)`: the token is checked early, but the tools are loaded in the endpoint, so a request answered with 429 does not pay for them.
- A refused token ends the request here, before the rate limiter. To limit guessing by IP, add that limit in front of `UseTqkMcpAccess`.

## Refused tokens and refused calls

Optional: implement `IMcpAccessEvents` and register it with `WithTqkAccessEvents`. It is scoped, so it takes its services from the constructor. Both methods have an empty default.

```csharp
public sealed class AppAccessEvents(IAuditService audit) : IMcpAccessEvents
{
    // Status 401 and "WWW-Authenticate: Bearer" are already set. error is null when no token was sent.
    public ValueTask OnTokenRejectedAsync(HttpContext context, string? error, CancellationToken ct)
    {
        context.Response.Headers.WWWAuthenticate = error is null
            ? "Bearer resource_metadata=\"https://example.com/.well-known/oauth-protected-resource\""
            : "Bearer error=\"invalid_token\"";
        return ValueTask.CompletedTask;
    }

    // Once per refused tools/call, before the client gets "Unknown tool". Not ct: a caller could leave early to avoid the audit.
    public async ValueTask OnToolRefusedAsync(McpToolRefusal refusal, CancellationToken ct)
        => await audit.WriteRefusedAsync(refusal.User, refusal.ToolName, refusal.Arguments?.ToJsonString(), refusal.IsRegistered, CancellationToken.None);
}
```

```csharp
.WithTqkAccess<AppAccessProvider>()
.WithTqkAccessEvents<AppAccessEvents>();
```

- `IsRegistered` tells a forbidden tool (true) from an unknown name (false). Tools served by a custom handler count as false.
- Malformed requests that the SDK rejects before any filter are not reported.
- An exception is logged; the client gets the same answer as without the events, unless `OnTokenRejectedAsync` had already written a body. The events cannot grant access.
- The provider failure (503) does not call `OnTokenRejectedAsync`.
- `OnToolRefusedAsync` gets its own scope, not the one of the HTTP request. The request is still reachable through `IHttpContextAccessor`, unless `PerSessionExecutionContext` is on.

## Limits

- Access is per **tool**, not per record: a tool that takes an id must still check that the caller owns it.
- Prompts and resources are not filtered; every accepted token sees them.
- `[Authorize]` on a tool makes `MapTqkMcp` throw at startup; decide in the provider.
- With protocol 2026-07-28, a hidden tool that uses `[McpHeader]` can reveal that it exists: the SDK validates the header (400) before any filter runs.
- Return only tools you decided on. Allowing every name in `request.Tools` opens each new tool automatically.
- The SDK option `CallToolWithAlternateHandler` replaces the pipeline this package hooks into and is not supported.
