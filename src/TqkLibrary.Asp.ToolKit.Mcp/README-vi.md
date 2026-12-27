# TqkLibrary.Asp.ToolKit.Mcp

[English](README.md) · **Tiếng Việt**

Phân quyền tool theo token cho MCP server viết bằng [ModelContextProtocol.AspNetCore](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore). Thư viện hỏi app đúng một câu: **token này thì trả lỗi, hay được dùng những tool nào?** Câu trả lời được áp cho cả `tools/list` và `tools/call`.

## Cài đặt

```
dotnet add package TqkLibrary.Asp.ToolKit.Mcp
```

## Cách dùng

```csharp
builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithTools<OrderTools>()
    .WithTqkAccess<AppAccessProvider>();

app.MapTqkMcp("/mcp");   // thay cho app.MapMcp("/mcp")
```

```csharp
public sealed class AppAccessProvider(ITokenService tokens) : IMcpAccessProvider
{
    public async ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken ct)
    {
        var owner = await tokens.FindOwnerAsync(request.Token, ct);
        if (owner is null)
            return McpAccessResult.Deny("token không tồn tại, hết hạn hoặc đã thu hồi");

        // [Need] là attribute của app, gắn trên hàm tool. Tool quên gắn thì bị ẩn.
        var tools = request.Tools
            .Where(t => t.Metadata.OfType<NeedAttribute>().Any(n => owner.Permissions.Contains(n.Permission)))
            .Select(t => t.ProtocolTool.Name);
        return McpAccessResult.Allow(tools, [new Claim(ClaimTypes.NameIdentifier, owner.Id)]);
    }
}
```

Tool đọc người gọi qua tham số `ClaimsPrincipal` hoặc `HttpContext.User`. App chạy thử được ở [samples](../samples/TqkLibrary.Asp.ToolKit.Mcp.Sample).

## Hành vi

| Trường hợp | Client nhận |
|---|---|
| Thiếu header `Authorization: Bearer`, hoặc app trả `Deny(error)` | 401; `error` chỉ ghi vào log |
| Provider ném exception hoặc trả null | 503, ghi log lỗi |
| Tool không nằm trong danh sách được phép | Ẩn khỏi `tools/list`; gọi thẳng thì nhận lỗi "Unknown tool" giống hệt tool không tồn tại |
| Lỡ dùng `MapMcp` thay cho `MapTqkMcp` | Không thấy và không gọi được tool nào |

- **Provider chạy ở mọi request HTTP.** Thư viện không cache và không lưu gì: kho token, hạn dùng, thu hồi, cache, rate limit đều do app lo.
- Tool do list handler riêng của app trả ra không có trong `request.Tools`, nhưng vẫn bị lọc: cho phép bằng tên.
- Kết quả `tools/list` được đánh dấu `cacheScope: private`, vì danh sách là của riêng một token.
- Scheme xác thực và fallback policy của app không áp lên endpoint này, và token MCP không mở được endpoint nào khác. Gắn `RequireAuthorization` lên endpoint thì báo lỗi.
- Ở chế độ stateful, `Allow` phải có claim `ClaimTypes.NameIdentifier`, thiếu thì SDK trả 403.

## Giới hạn

- Quyền tính theo **tool**, không theo bản ghi: tool nhận id thì vẫn phải tự kiểm người gọi có quyền với bản ghi đó không.
- Prompt và resource không được lọc; token hợp lệ nào cũng thấy.
- Tool gắn `[Authorize]` làm `MapTqkMcp` báo lỗi lúc khởi động; hãy quyết trong provider.
- Với giao thức 2026-07-28, tool bị ẩn có dùng `[McpHeader]` vẫn có thể lộ là có thật: SDK kiểm header (trả 400) trước mọi filter.
- Chỉ trả về tool đã xét. Cho phép mọi tên trong `request.Tools` thì tool mới thêm sẽ tự mở.
- Không hỗ trợ `CallToolWithAlternateHandler` của SDK, vì nó thay hẳn đoạn xử lý mà thư viện chen vào.
