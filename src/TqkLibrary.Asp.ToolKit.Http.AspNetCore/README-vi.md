# TqkLibrary.Asp.ToolKit.Http.AspNetCore

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http.AspNetCore/README.md) · **Tiếng Việt**

Phía server ASP.NET Core cho [Contracts](../TqkLibrary.Asp.ToolKit.Contracts/README-vi.md) và batch client của
[Http](../TqkLibrary.Asp.ToolKit.Http/README-vi.md):

- `AddApiContracts()`: controller cài interface contract thì lấy route, HTTP method, binding và status thành công từ
  interface.
- `UseTqkBatch()`: endpoint batch `multipart/mixed` (phía client là `BatchBuilder`).

## Cài đặt

```
dotnet add package TqkLibrary.Asp.ToolKit.Http.AspNetCore
```

## Controller theo contract

```csharp
builder.Services.AddControllers()
    .AddTqkApiEnvelope()   // ViewModels.AspNetCore
    .AddApiContracts();

[ApiController]
public sealed class ProductController : ControllerBase, IProductApi
{
    public Task<ProductDto> GetAsync(int id, CancellationToken cancellationToken) => ...; // không cần [Route]/[HttpGet]
}
```

- Contract giữ toàn bộ route (không cộng `[Route]` của controller), HTTP method, nguồn binding từng tham số và
  `[ApiStatusCode]` (thêm `ProducesResponseType` và trả đúng status; 204 thì bỏ body).
- Tham số body kiểu `Stream` được gắn thẳng vào body request (không formatter, không buffer).
- Action tự giữ route hoặc `Http*` thì phải khớp contract, không thì lúc khởi động ném `InvalidOperationException`.
  Attribute khác (`[Authorize]`, filter) vẫn có tác dụng.
- Cài method contract bằng method public (cài tường minh `IFoo.Bar` không phải action MVC).
- Controller không cài contract nào thì giữ nguyên.

## Endpoint batch

```csharp
app.UseTqkRequestId();
app.UseTqkBatch("/api/$batch", o => o.MaxItems = 50);
app.UseTqkApiExceptionWrapper();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
```

Mỗi item chạy qua mọi thứ đăng ký **sau** `UseTqkBatch`, tuần tự theo thứ tự nhận:

- `HttpContext` riêng: method, path, query, header lấy từ part; header kế thừa từ batch
  (`TqkBatchOptions.InheritedHeaders`, mặc định `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`;
  header cùng tên trong part thắng); body là stream của part, đọc một chiều, không buffer;
- DI scope riêng (dispose sau item), `Items` riêng, request id `<batchId>:<itemId>`; dùng chung kết nối, TLS,
  `RequestAborted`;
- xác thực chạy lại cho từng item từ header kế thừa; `User` khởi đầu bằng user của batch;
- response của item ghi thẳng ra output batch (head part ở lần ghi đầu, rồi body, có flush); phần upload chưa đọc
  được bỏ qua trước khi sang part sau.

Gọi `UseRouting`/`UseAuthentication`/`UseAuthorization` tường minh sau `UseTqkBatch`: không gọi thì `WebApplication`
tự thêm chúng ở đầu pipeline, trước batch, và item sẽ không được route.

Lỗi: xem bảng trong [README.md](README.md#batch-endpoint) (mã `BATCH_TOO_LARGE`, `BATCH_NESTED_NOT_ALLOWED`,
`BATCH_PATH_NOT_ALLOWED`, `BATCH_ITEM_SKIPPED`; lỗi sau khi item đã ghi thì abort kết nối). Item không atomic.

### Ghi chú host

- Response batch tắt buffer, đặt `Content-Encoding: identity` và `X-Accel-Buffering: no` để middleware nén và nginx
  không giữ lại.
- IIS: dynamic compression buffer response, cần loại `multipart/mixed` (hoặc path batch). ANCM out-of-process nói
  HTTP/1.1 với Kestrel, batch vẫn chạy. IIS không có h2c: `http://` luôn là HTTP/1.1.
- Cloudflare: body request tối đa 100 MB (tuỳ gói), origin phải gửi byte đầu trong khoảng 100 s; batch có item đầu
  chậm hoặc upload lớn có thể chạm giới hạn này.
