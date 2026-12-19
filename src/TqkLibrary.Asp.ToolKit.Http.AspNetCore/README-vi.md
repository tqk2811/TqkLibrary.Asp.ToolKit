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

Middleware đăng ký **trước** `UseTqkBatch` (rate limit, CORS, log request...) chạy **một lần cho cả batch**, không
phải từng item: rate limiter đặt ở đó đếm batch 20 item là một request. Chính sách cần áp cho từng item thì đặt sau
`UseTqkBatch`. Routing hoặc xác thực đã chạy trên request batch thì middleware ghi cảnh báo một lần.

Một batch một danh tính: mọi item chạy dưới người gọi batch. `Authorization` và `Cookie` luôn kế thừa từ request
batch, kể cả khi bị bỏ khỏi `InheritedHeaders` (các mục khác đổi tuỳ ý); part tự mang `Authorization` hoặc `Cookie`
nhận 400 `VALIDATION_FAILED`. Client không chép hai header này vào part và ném lỗi ở `Add` nếu request có
`Authorization`/`Cookie` khác của batch. Mỗi user một batch riêng. Part không thay được `Host` và header hop-by-hop.

Mặc định (đổi được qua `TqkBatchOptions`): `InheritedHeaders` = `Authorization`, `Cookie` (luôn có) +
`Accept-Language`, `Accept`, `User-Agent`; `MaxPartBodySize` = 30 MiB; `MaxItems` = 20; `AllowedPathPrefixes` =
`api/` (so theo ranh giới segment: `api` cho `api` và `api/...`, không cho `apix`).

Lưu ý:

- Item chạy lần lượt: item chậm, hoặc download mà client đọc chậm, làm trễ mọi item sau.
- Response batch đã bắt đầu (đã ghi head item đầu) thì status ngoài luôn là 200; lỗi tính theo item, hoặc abort kết nối.
- Mỗi item có `IHttpMaxRequestBodySizeFeature` riêng, khởi đầu bằng `MaxPartBodySize`, nên `[RequestSizeLimit]` có tác
  dụng theo item; cả batch vẫn chịu giới hạn request của server.
- Đọc/ghi body đồng bộ theo `AllowSynchronousIO` của request batch (dùng chung với item).
- Status và header của item chỉ đọc sau khi item bắt đầu ghi, như Kestrel. Head part không có `Content-Length`.
- Không có trailer, upgrade kết nối hay WebSocket trong batch.
- `IHttpContextAccessor.HttpContext` trỏ vào item khi item chạy rồi trả về batch; việc nền item bỏ lại sẽ thấy context batch.
- Giới hạn parser: header part 100 dòng / 16 KiB, head `application/http` 100 header / 64 KiB.

Lỗi: xem bảng trong [README.md](README.md#batch-endpoint) (mã `BATCH_TOO_LARGE`, `BATCH_NESTED_NOT_ALLOWED`,
`BATCH_PATH_NOT_ALLOWED`, `BATCH_ITEM_SKIPPED`; lỗi sau khi item đã ghi thì abort kết nối). Item không atomic.

### Ghi chú host

- Response batch tắt buffer, đặt `Content-Encoding: identity` và `X-Accel-Buffering: no` để middleware nén và nginx
  không giữ lại.
- IIS: dynamic compression buffer response, cần loại `multipart/mixed` (hoặc path batch). ANCM out-of-process nói
  HTTP/1.1 với Kestrel, batch vẫn chạy. IIS không có h2c: `http://` luôn là HTTP/1.1.
- Cloudflare: body request tối đa 100 MB (tuỳ gói), origin phải gửi byte đầu trong khoảng 100 s; batch có item đầu
  chậm hoặc upload lớn có thể chạm giới hạn này.
