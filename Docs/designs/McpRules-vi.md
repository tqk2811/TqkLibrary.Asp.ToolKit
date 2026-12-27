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

## Câu hỏi còn mở

- Chuyển các app đang tự viết MCP sang gói này: chưa làm, mỗi app một nhánh.
- Có lọc cả prompt và resource không: chưa có app nào cần.
