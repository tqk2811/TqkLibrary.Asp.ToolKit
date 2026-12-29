# Luật của gói `TqkLibrary.Asp.ToolKit.Mcp`

Nơi DUY NHẤT ghi luật đã chốt về phân quyền tool MCP theo token; dành cho người sửa thư viện. Cách dùng xem [README-vi.md](../../src/TqkLibrary.Asp.ToolKit.Mcp/README-vi.md). Code thắng tài liệu: thấy lệch thì sửa tài liệu theo code hoặc ghi backlog.

## Ranh giới thư viện và app

| Luật | Code |
|---|---|
| Thư viện chỉ hỏi app một câu: token này trả lỗi hay được dùng những tool nào (user chốt 2026-12-28) | [IMcpAccessProvider](../../src/TqkLibrary.Asp.ToolKit.Mcp/Interfaces/IMcpAccessProvider.cs) |
| Thư viện không quản cache (user chốt 2026-12-28) | không có code cache |
| Thư viện không quản kho token: không sinh token, không có bảng, không có gói EF Core (suy từ hai luật trên) | không có |

## Cách thực thi

| Luật | Lý do | Code |
|---|---|---|
| Một câu trả lời dùng cho cả `tools/list` và `tools/call` | Tool bị ẩn thì cũng không gọi được | [McpToolAccessFilterSetup](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpToolAccessFilterSetup.cs) |
| Lớp kiểm nằm trước mọi filter đăng ký qua builder; lượt gọi được kiểm cả ở tầng message (chỉ `PostConfigure` riêng chạy sau của app mới chen ra ngoài được) | Lọc được tool động, và chặn trước khi SDK tạo task | như trên |
| Kết quả `tools/list` luôn là `cacheScope: private` | Thiếu trường này thì client coi là `public`, danh sách của token này có thể lọt sang token khác | như trên |
| Tool bị cấm trả lỗi giống tool không tồn tại | Không lộ là tool có thật | như trên |
| Provider lỗi thì trả 503, không phải 401 | Token có thể vẫn đúng; client nhận 401 thường bỏ token | [McpAccessGate](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpAccessGate.cs) |
| Không đăng ký authentication scheme | Scheme duy nhất trong app tự thành scheme mặc định, khi đó token MCP có thể mở API thường | [McpAccessExtensions](../../src/TqkLibrary.Asp.ToolKit.Mcp/Extensions/McpAccessExtensions.cs) |
| Tool gắn `[Authorize]` hoặc endpoint gắn `RequireAuthorization` thì báo lỗi | Attribute đó làm hỏng `tools/list` của mọi token; policy trên endpoint thì bị tắt âm thầm | [McpAccessExtensions](../../src/TqkLibrary.Asp.ToolKit.Mcp/Extensions/McpAccessExtensions.cs) |

## Middleware và events (đều không bắt buộc)

| Luật | Lý do | Code |
|---|---|---|
| `UseTqkMcpAccess` kiểm token trước rate limiter, chỉ với endpoint của `MapTqkMcp`; không gọi nó thì mọi thứ như cũ (user chốt 2026-12-28) | App chia rate limit theo token, mà endpoint kiểm token sau rate limiter | [McpAccessGate](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpAccessGate.cs) |
| Endpoint dùng lại câu trả lời của middleware một lần, đúng endpoint đó, và luôn dựng lại `HttpContext.User` từ câu trả lời (user chốt 2026-12-28) | Provider chỉ bị hỏi một lần; authentication chạy ở giữa có thể đã thay hoặc thêm identity | như trên |
| `IMcpAccessEvents.OnTokenRejectedAsync` được đổi status, header, body của lần từ chối token; không gọi khi provider lỗi 503 (user chốt 2026-12-28) | App cần `resource_metadata`, `invalid_token`, thân JSON hoặc 403 | như trên |
| `IMcpAccessEvents.OnToolRefusedAsync` gọi đúng một lần cho mỗi `tools/call` mà gói này từ chối, kể cả tên không tồn tại; request sai định dạng bị SDK loại trước filter thì không (user chốt 2026-12-28) | App phải ghi audit mọi lượt gọi, mà lượt bị từ chối không tới filter của app | [McpToolAccessFilterSetup](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpToolAccessFilterSetup.cs) |
| Events ném exception thì chỉ ghi log: không mở quyền, không đổi lỗi client nhận (trừ body mà `OnTokenRejectedAsync` đã ghi); client tự huỷ thì không ghi log lỗi (user chốt 2026-12-28) | Lỗi audit không được thành lỗ hổng | hai file trên |
| `OnToolRefusedAsync` luôn chạy trong scope do thư viện tạo | Ở stateful, SDK chạy message filter với service gốc của app, scope của request chỉ mở sau đó | [McpToolAccessFilterSetup](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpToolAccessFilterSetup.cs) |
| `Allow` nhận hàm nạp danh sách tool: chỉ gọi ở endpoint, một lần; lỗi thì 503 | Request bị rate limiter chặn không phải trả giá tra quyền | [McpAccessResult](../../src/TqkLibrary.Asp.ToolKit.Mcp/Models/McpAccessResult.cs) |
| Middleware trả lại `HttpContext.User` ban đầu khi request xong | Trang lỗi do middleware ngoài chạy lại không được mang danh nghĩa token | [McpAccessGate](../../src/TqkLibrary.Asp.ToolKit.Mcp/McpAccessGate.cs) |

## Câu hỏi còn mở

- Khi nào phát hành bản chính thức 1.0.0: đang ở `1.0.0-preview.2` (2026-12-29), đã có ba app dùng.
- Có lọc cả prompt và resource không: chưa làm, chờ user quyết; hiện prompt và resource hiện cho mọi token hợp lệ.
