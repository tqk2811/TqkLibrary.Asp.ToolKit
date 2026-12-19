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
- Controller được khai lặp lại đúng như contract nhưng không được khai khác (user chốt 2026-12-19). Lúc khởi động ném
  `ApiContractException` liệt kê mọi chỗ lệch (controller, action, member của interface, giá trị contract và giá trị
  controller); analyzer đi kèm gói này báo đúng các lỗi đó lúc build:

  | Mã | Lệch |
  | --- | --- |
  | `TQKASP001` | `[Route]` của controller khác prefix `[ApiRoute]` của contract (contract không prefix thì không được có `[Route]` ở controller; controller cài nhiều contract chỉ giữ được `[Route]` bằng tất cả, nên bỏ đi) |
  | `TQKASP002` | template của `[Route]` / `[HttpGet("..")]` / `[AcceptVerbs(Route = ..)]` trên action, cộng với `[Route]` của controller, khác route contract |
  | `TQKASP003` | `[HttpGet]`/`[HttpPost]`/.../`[AcceptVerbs]` khai method nào khác method của contract |
  | `TQKASP004` | nguồn `[FromRoute]`/`[FromQuery]`/`[FromBody]`/`[FromHeader]`/`[FromForm]`/`[FromServices]` khác nguồn của contract (`[ApiFrom*]` tường minh hoặc suy bởi `ApiBindingRules`) |
  | `TQKASP005` | `Name` của `[FromQuery]`/`[FromRoute]`/`[FromHeader]` khác tên của contract (không phân biệt hoa thường) |
  | `TQKASP006` | `[ProducesResponseType]` 2xx khác `[ApiStatusCode]` (mặc định 200); mã không phải 2xx và kiểu response không kiểm |

  Template so không phân biệt hoa thường, bỏ `/` đầu cuối; token route như `[controller]` không được thay (tính là lệch).
  Tham số contract bỏ qua (`CancellationToken`) không kiểm. Attribute khác (`[Authorize]`, filter) không đụng tới và vẫn
  có tác dụng.
- Cài method contract bằng method public (cài tường minh `IFoo.Bar` không phải action MVC).
- Controller không cài contract nào thì giữ nguyên (không kiểm, không sửa).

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

Các item **độc lập**: batch không hứa thứ tự hay phụ thuộc giữa chúng. Middleware chạy chúng **song song** (tối đa
`MaxConcurrency`, mặc định 8) qua mọi thứ đăng ký **sau** `UseTqkBatch`; việc chạy theo thứ tự nào đó không phải hợp
đồng. Việc phụ thuộc nhau (upload rồi gắn metadata) phải gửi request riêng. Mỗi item có:

- `HttpContext` riêng: method, path, query, header lấy từ part; header kế thừa từ batch
  (`TqkBatchOptions.InheritedHeaders`, mặc định `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`;
  header cùng tên trong part thắng);
- DI scope riêng (dispose sau item), `Items` riêng, `IHttpBodyControlFeature` riêng, `IHttpRequestLifetimeFeature`
  riêng, request id `<batchId>:<itemId>`; dùng chung feature kết nối và TLS;
- xác thực chạy lại cho từng item từ header kế thừa; `User` khởi đầu bằng user của batch.

Body request: part có body tới `MaxBufferedRequestSize` (mặc định 64 KiB) được buffer (bộ đệm theo `Content-Length`,
hoặc nới dần khi đọc), item chạy ngay trong lúc đọc
part sau. Body dài hơn là **upload**: item đọc thẳng từ kết nối, part sau chỉ được đọc khi upload đã đọc hết, nên các
upload chạy lần lượt trên dây (client gửi chúng cuối cùng).

Response: response JSON (`application/json`, `application/problem+json`, `+json`) hoặc không có body thì được buffer
(tới `MaxBufferedResponseSize`, mặc định 1 MiB). Response khác (download), hoặc body JSON vượt giới hạn, **chờ ở cổng**
tại lần ghi body đầu tiên, không buffer gì. Một writer chạy cạnh vòng đọc ghi mỗi part đã buffer ngay khi item của nó
xong và không có item nào đang stream, nên part xong đi trước trong lúc item khác còn chạy (không theo thứ tự nào: ghép
part theo `Content-ID`). Item chờ ở cổng được thả từng cái một, mỗi cái stream thẳng part của nó; mặc định là khi mọi
item đã xong hoặc đang chờ (nên download thường ở cuối). Ví dụ request 2 (JSON), 3 (download), 4 (JSON), 1 (upload) →
response 2, 4, 1 theo thứ tự xong, rồi 3.

- Upload bắt đầu response trước khi đọc hết body thì không bị giữ ở cổng: lúc đó nó là nơi duy nhất đọc body batch, nên
  được stream ngay (sau các part đã xong) và đọc tiếp body của nó.
- `MaxPendingStreams` (mặc định 8): giới hạn cứng số item đang dở (đang chạy, chờ ở cổng hoặc đang stream), nên cũng
  là giới hạn số item chờ ở cổng. Item sau chỉ bắt đầu khi số item đang dở nhỏ hơn giới hạn; trong lúc chờ, batch stream
  một item đang chờ để có chỗ. Đặt nhỏ hơn `MaxConcurrency` thì cũng giảm số item chạy cùng lúc.
- `PendingStreamTimeout` (mặc định 30 s): thời gian item chờ ở cổng được phép trong lúc batch KHÔNG tiến triển. Mỗi
  part được ghi và mỗi item được thả chạy xong trả lại đủ thời gian cho mọi item đang chờ; thời gian dừng đếm khi item
  khác đang stream. Quá hạn thì item nhận part 504 `INTERNAL_ERROR`.
- `ContinueOnError = false`: item dừng ở cổng với status >= 400 làm batch dừng ngay, item chưa chạy bị bỏ qua.
- Item chờ ở cổng giữ DI scope và mọi thứ nó đang giữ (lock, transaction, file) tới khi được thả và chạy xong: đừng
  giữ lock qua lần ghi body đầu của download.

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
`api/` (so theo ranh giới segment: `api` cho `api` và `api/...`, không cho `apix`); `MaxConcurrency` = 8;
`MaxPendingStreams` = 8; `PendingStreamTimeout` = 30 s; `MaxBufferedRequestSize` = 64 KiB;
`MaxBufferedResponseSize` = 1 MiB.

Lưu ý:

- Download chờ ở cổng được stream khi mọi item đã xong hoặc đang chờ (hoặc để có chỗ dưới `MaxPendingStreams`): item
  JSON chậm làm trễ các download; download client đọc chậm làm trễ mọi part sau nó.
- Item dùng chung feature mức kết nối (kể cả `IConnectionItemsFeature`): code đụng tới chúng từ nhiều item phải thread-safe.
- `ContinueOnError = false`: sau item lỗi đầu tiên, item chưa chạy nhận 424 `BATCH_ITEM_SKIPPED`, item đang chạy vẫn chạy xong.
- Response batch đã bắt đầu (đã ghi head item đầu) thì status ngoài luôn là 200; lỗi tính theo item, hoặc abort kết nối.
- Mỗi item có `IHttpMaxRequestBodySizeFeature` riêng, khởi đầu bằng `MaxPartBodySize`, nên `[RequestSizeLimit]` có tác
  dụng theo item; cả batch vẫn chịu giới hạn request của server.
- Đọc/ghi body đồng bộ theo `AllowSynchronousIO` của item (khởi đầu bằng giá trị của request batch).
- Status và header của item chỉ đọc sau khi item bắt đầu ghi, như Kestrel. Head part không có `Content-Length`.
- Không có trailer, upgrade kết nối hay WebSocket trong batch.
- `IHttpContextAccessor.HttpContext` trỏ vào item trong luồng async của chính item (mỗi item thấy context của nó);
  item xong thì xoá, việc nền item bỏ lại sẽ thấy null. Request batch giữ context của nó: middleware trước
  `UseTqkBatch` vẫn thấy sau batch. Luồng của item không chép các giá trị `AsyncLocal` của batch (nhờ vậy context batch
  còn nguyên); chỉ `Activity.Current` và culture hiện tại được mang sang.
- Giới hạn parser: header part 100 dòng / 16 KiB, head `application/http` 100 header / 64 KiB.

Lỗi: xem bảng trong [README.md](README.md#batch-endpoint) (mã `BATCH_TOO_LARGE`, `BATCH_NESTED_NOT_ALLOWED`,
`BATCH_PATH_NOT_ALLOWED`, `BATCH_ITEM_SKIPPED`; lỗi trước khi part lên dây thành part lỗi 500, chờ cổng quá hạn
(không tiến triển) thành 504, lỗi sau khi part đã lên dây thì abort kết nối; body batch hỏng (multipart sai, lỗi đọc,
vượt giới hạn request) trước khi ghi gì thì 400 cho cả batch, sau đó thì abort kết nối). Item không atomic.

### Ghi chú host

- Response batch tắt buffer, đặt `Content-Encoding: identity` và `X-Accel-Buffering: no` để middleware nén và nginx
  không giữ lại.
- IIS: dynamic compression buffer response, cần loại `multipart/mixed` (hoặc path batch). ANCM out-of-process nói
  HTTP/1.1 với Kestrel, batch vẫn chạy. IIS không có h2c: `http://` luôn là HTTP/1.1.
- Cloudflare: body request tối đa 100 MB (tuỳ gói), origin phải gửi byte đầu trong khoảng 100 s; batch có item đầu
  chậm hoặc upload lớn có thể chạm giới hạn này.
