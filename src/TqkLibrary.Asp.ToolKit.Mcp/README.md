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
| No `Authorization: Bearer` header, or `Deny(error)` | 401; `error` goes to the log only |
| The provider throws or returns null | 503, logged as an error |
| Tool not in the allowed list | Hidden from `tools/list`; calling it gives the same "Unknown tool" error as a missing tool |
| Endpoint mapped with `MapMcp` by mistake | No tool is listed or callable |

- **The provider runs on every HTTP request.** The package caches nothing and stores nothing: storage, expiry, revocation, caching and rate limiting belong to the app.
- Tools served by a custom list handler are not in `request.Tools`, but they are filtered too: allow them by name.
- `tools/list` responses are marked `cacheScope: private`, because the list belongs to one token.
- The app's authentication schemes and fallback policy do not apply to the endpoint, and an MCP token opens nothing else. `RequireAuthorization` on the endpoint throws.
- In stateful mode `Allow` must include a `ClaimTypes.NameIdentifier` claim, otherwise the SDK answers 403.

## Limits

- Access is per **tool**, not per record: a tool that takes an id must still check that the caller owns it.
- Prompts and resources are not filtered; every accepted token sees them.
- `[Authorize]` on a tool makes `MapTqkMcp` throw at startup; decide in the provider.
- With protocol 2026-07-28, a hidden tool that uses `[McpHeader]` can reveal that it exists: the SDK validates the header (400) before any filter runs.
- Return only tools you decided on. Allowing every name in `request.Tools` opens each new tool automatically.
- The SDK option `CallToolWithAlternateHandler` replaces the pipeline this package hooks into and is not supported.
