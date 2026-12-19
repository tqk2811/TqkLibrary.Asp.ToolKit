# Thiết kế Contract HTTP và batch request

Thiết kế thay `TqkLibrary.Http` bằng client trong repo, thêm interface contract dùng chung giữa controller ASP và bên
gọi, batch request và HTTP/2. Người đọc: người viết/duy trì các gói `Http`, `Contracts`, `Http.AspNetCore`,
`Http.Generator`. Code thắng tài liệu: thấy lệch thì sửa tài liệu theo code hoặc ghi backlog
([Backlog-vi.md](../Backlog-vi.md)).

## Tóm tắt quyết định (đã chốt 2026-12-19)

- **JSON dùng System.Text.Json** ở client, contract và batch (user chốt 2026-12-19, đổi từ Newtonsoft). Mặc định
  `JsonSerializerDefaults.Web` + bỏ null khi ghi, giữ chuỗi rỗng; trùng với mặc định của `ViewModels.AspNetCore`
  (`TqkApiEnvelopeOptions` dùng STJ Web + `WhenWritingNull`) nên server KHÔNG phải sửa. App nào cấu hình MVC bằng
  `AddNewtonsoftJson` thì tự truyền `JsonSerializerOptions` khớp vào `ApiBase`.
- Attribute contract là của thư viện, tiền tố `Api` (`ApiGet`, `ApiFromBody`…). **Không phụ thuộc
  `Microsoft.AspNetCore.Mvc.Core`** ở `Contracts` và client.
- Interface contract: method trả `Task` hoặc `Task<T>`; `CancellationToken` được phép nhưng không gửi đi.
- **Batch wire = `multipart/mixed`** (không dùng JSON envelope; user chốt 2026-12-19): mỗi item là một part
  `application/http` chứa nguyên request/response HTTP/1.1. Lý do: dữ liệu trên dây đi tuần tự, part sau chỉ tới khi
  part trước xong, nên mang được cả body stream mà không phải nhúng base64 vào JSON.
- **Batch có hỗ trợ stream** cả download (`Task<Stream>`) lẫn upload (body `Stream`) (user chốt 2026-12-19):
  - client tự **dời item stream xuống cuối batch**, sau mọi item JSON, giữ thứ tự tương đối giữa các item stream;
    nên thứ tự chạy của item stream khác thứ tự `Add`;
  - item stream đọc tuần tự: item stream N chưa đọc hết hoặc chưa dispose mà đụng item N+1 thì
    `InvalidOperationException` ghi rõ cả hai id ("read it to end, dispose it, or call Skip()"); dispose thì bỏ phần
    còn lại;
  - `Skip()` trên `BatchItemHandle`/`BatchStreamHandle`/handle kết quả (user chốt 2026-12-19): đánh dấu bỏ item, gọi
    trước hay sau `SendAsync` đều được; tới lượt (hoặc ngay nếu đang là item hiện tại) thì body bị đọc bỏ không cần mở,
    item sau đọc được; `OpenAsync`/`GetResult` sau `Skip()` ném `InvalidOperationException`; stream đã mở thì không
    `Skip()` được, dispose để bỏ;
  - chỉ body thật sự là stream (`StreamContent`, multipart, body `Stream` của contract) và kết quả `Task<Stream>` mới
    bị dời xuống cuối; body đã buffer (`FormUrlEncodedContent`, `StringContent`, `ByteArrayContent`) giữ vị trí như
    JSON (user chốt 2026-12-19);
  - kết quả batch (`BatchResult`) là `IAsyncDisposable`/`IDisposable`, giữ `HttpResponseMessage`.
- **HTTP/2 chỉ là cấu hình transport** (user chốt 2026-12-19): request mặc định Version 2.0 +
  `RequestVersionOrLower`; handler mặc định bật `EnableMultipleHttp2Connections`. Muốn chạy song song thì
  `Task.WhenAll` các lời gọi thường; KHÔNG có chế độ batch "Parallel". Batch server vẫn có ích cho HTTP/1.1, proxy,
  thứ tự chạy, một lượt qua pipeline (auth, rate limit).
- **Một batch một danh tính** (user chốt 2026-12-19): item dùng `User` của batch; `Authorization` và `Cookie` LUÔN
  kế thừa (không bỏ được khỏi `InheritedHeaders`); part tự mang `Authorization`/`Cookie` → item 400
  `VALIDATION_FAILED`; client không chép hai header này vào part, request có giá trị khác của batch → ném lỗi ở `Add`.
  User khác nhau dùng batch riêng.
- **Mặc định batch server** (user chốt 2026-12-19, đổi được qua `TqkBatchOptions`): `InheritedHeaders` =
  `Authorization`, `Cookie` (luôn có) + `Accept-Language`, `Accept`, `User-Agent` (đổi được); `MaxPartBodySize` 30 MiB;
  `MaxItems` 20; `AllowedPathPrefixes` `api/`.
- Ngoài phạm vi: phụ thuộc giữa các item (`dependsOn`); ghi backlog.
- Chia đợt: đợt 1 = `Contracts` + `Http` (client, wire dùng chung) + chuyển `Integration`; đợt 2 = `Http.AspNetCore`
  (convention + endpoint batch); đợt 3 = `Http.Generator` (đã làm).

## HTTP/2

| Địa chỉ | Mặc định (`2.0`, `RequestVersionOrLower`) | Ghi chú |
| --- | --- | --- |
| `https://` server có HTTP/2 | HTTP/2 (ALPN) | |
| `https://` server chỉ HTTP/1.1, hoặc proxy/CDN hạ cấp | HTTP/1.1, tự hạ | không lỗi |
| `http://` (localhost, mạng nội bộ) | HTTP/1.1 | .NET không thử h2c |
| `http://` mà Kestrel nghe `Http2`/`Http1AndHttp2` | gọi `BaseApi.UseHttp2Cleartext()` | `RequestVersionExact`; server không hỗ trợ thì lỗi |

- `BaseApi.HttpVersion`, `BaseApi.HttpVersionPolicy` chỉnh được; `RequestBuilder` gán vào từng `HttpRequestMessage`
  (HttpClient tự gửi HTTP/1.1 nếu request không đặt version).
- `Integration.AddApiHttpClientFactory` dựng `SocketsHttpHandler` với `EnableMultipleHttp2Connections = true`;
  không đặt `PooledConnectionLifetime` vì `IHttpClientFactory` đã xoay vòng handler.

## Định dạng wire của batch

Request: `POST {BatchPath}` (mặc định `api/$batch`), `Content-Type: multipart/mixed; boundary=...`,
`Accept: multipart/mixed, application/json`, tuỳ chọn `X-Batch-Continue-On-Error: false`.

```
--b
Content-Type: application/http; msgtype=request
Content-ID: <1>

GET /api/users/5?expand=roles HTTP/1.1
Accept-Language: vi

--b
Content-Type: application/http; msgtype=request
Content-ID: <2>

POST /api/orders HTTP/1.1
Content-Type: application/json; charset=utf-8

{"productId":3}
--b--
```

Response (HTTP 200 khi bản thân batch hợp lệ), part theo đúng thứ tự request:

```
--r
Content-Type: application/http; msgtype=response
Content-ID: <1>

HTTP/1.1 200 OK
X-Request-Id: req_abc:1
Content-Type: application/json; charset=utf-8

{"requestId":"req_abc:1","data":{"id":5}}
--r--
```

- Body của part response là đúng envelope của lời gọi đơn (`ApiResponse<T>` / `ApiErrorResponse`), hoặc stream.
- `Content-Length` trong part được ghi khi biết nhưng bên đọc không tin nó: body là phần còn lại tới boundary.
- Lỗi cấp batch (không phải multipart, quá `MaxItems`…) trả status lỗi với `ApiErrorResponse` JSON như lời gọi đơn.
- Mã lỗi trong `ApiErrorCodes`: `BATCH_TOO_LARGE`, `BATCH_NESTED_NOT_ALLOWED`, `BATCH_PATH_NOT_ALLOWED`,
  `BATCH_ITEM_SKIPPED`.
- Code wire dùng chung (namespace `TqkLibrary.Asp.ToolKit.Http.Batch.Wire`): `ApplicationHttpContent` (ghi part,
  copy body từ `HttpContent` không buffer, flush sau mỗi part), `MultipartMixedWriter`, `MultipartMixedReader` (đọc
  forward-only, body part là stream), `ApplicationHttpReader`/`ApplicationHttpHead` (đọc start line + header, để
  nguyên body). Server đợt 2 dùng lại chính các lớp này.

## Bố cục gói

| Gói | Phụ thuộc | Nội dung |
| --- | --- | --- |
| `ViewModels` | không | envelope, mã lỗi batch |
| `Contracts` | không (không ASP) | attribute `Api*`, luật binding, đọc contract bằng reflection |
| `Http` | ViewModels, Logging.Abstractions | `BaseApi`, `RequestBuilder`, `UrlBuilder`, `ApiException`, handler cookie/redirect, unwrap envelope, batch client + wire |
| `Integration` | Http | typed HttpClient factory, download/post, cookie persistence, `ApiBase` |
| `Http.AspNetCore` (đợt 2) | Contracts, Http (wire), ViewModels.AspNetCore | convention MVC chép route/binding từ interface sang controller, endpoint batch |
| `Http.Generator` (đợt 3, đã làm) | netstandard2.0, Roslyn 4.13 | không phải gói riêng: dll nằm trong `analyzers/dotnet/cs` của gói `Http`; cài interface contract lên lớp `partial` và sinh `XxxRequests` |

## API client (gói `Http`)

- `BaseApi`: `CreateRequest()` (public, cho code sinh ra) / `Build()` (protected virtual), `SetBearerToken`,
  `BatchPath`, `Batch()`, `JsonSerializerOptions`, `HttpVersion`, `HttpVersionPolicy`, `UseHttp2Cleartext()`.
- `RequestBuilder`: fluent như bản cũ; `ToBatchPart(id)` xuất part không gửi (body không phải JSON → item stream).
- Unwrap envelope: `ExecuteApiAsync<T>`, `ExecuteApiResponseAsync<T>`, `ExecuteApiVoidAsync`.
- `ApiException`: thêm `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse` (không có thì lấy `X-Request-Id`).
- Batch: `api.Batch()` → `BatchBuilder.Add(request)` → `BatchItemHandle` → `.As<T>()` / `.AsResponse<T>()` /
  `.AsVoid()` / `.AsStream()` (phải gọi trước khi gửi) → `SendAsync(ct)` trả `BatchResult`.
  - Item JSON được đọc xong trong `SendAsync`: `GetResult()` đồng bộ dùng được.
  - Item ở vùng stream: `GetResultAsync()`; `BatchStreamHandle.OpenAsync()` trả stream gắn với kết nối.
  - Lỗi cấp batch ném ở `SendAsync`; lỗi từng item ném `ApiException` khi lấy kết quả.
  - Kết nối đứt giữa chừng một part: item đó và mọi item sau đều lỗi cùng một `ApiException`.

## Hành vi server (đợt 2, đã làm: gói `Http.AspNetCore`)

Chi tiết dùng và ghi chú host (IIS, Cloudflare) ở [README của gói](../../src/TqkLibrary.Asp.ToolKit.Http.AspNetCore/README.md).


- Chạy **tuần tự** theo thứ tự part nhận được; đọc part tiếp theo chỉ sau khi item trước xong.
- `UseTqkBatch` đặt sau `UseTqkRequestId`, TRƯỚC exception wrapper/routing/auth; item chạy qua phần pipeline phía sau
  (`next`) với `HttpContext` con dựng từ `FeatureCollection` mới (chỉ dùng chung feature kết nối/TLS/lifetime và
  `IHttpBodyControlFeature`). Middleware đặt TRƯỚC `UseTqkBatch` (rate limit, CORS, log) chạy MỘT lần cho cả batch;
  routing/auth đã chạy trên request batch thì ghi cảnh báo một lần.
- Mỗi item một DI scope riêng, một `HttpContext` con: header được phép kế thừa từ batch (whitelist cấu hình, mặc định
  `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`; header của part thắng, trừ `Host` và header
  hop-by-hop `Connection`, `Transfer-Encoding`, `Expect`, `Upgrade`, `Keep-Alive`, `TE`, `Trailer`, `Proxy-*` bị bỏ).
  Xác thực **chạy lại từng item** từ header kế thừa (auth middleware đứng sau batch); `User` khởi đầu bằng `User` của
  batch. Danh tính: xem "Một batch một danh tính" ở tóm tắt.
- Item chạy lần lượt: item chậm (hoặc download client đọc chậm) làm trễ các item sau; response batch đã bắt đầu thì
  status ngoài luôn 200.
- Feature con giống Kestrel: `IHttpMaxRequestBodySizeFeature` riêng mỗi item (khởi đầu `MaxPartBodySize`, chỉ đọc khi
  đã đọc body) để `[RequestSizeLimit]` có tác dụng; đọc/ghi đồng bộ theo `AllowSynchronousIO`; status/header chỉ đọc
  sau khi bắt đầu ghi; hoàn tất item thì complete `PipeWriter`; head part response không có `Content-Length` (boundary
  đóng khung body). Không hỗ trợ trailer/upgrade/WebSocket. `IHttpContextAccessor` trỏ vào item khi item chạy.
- Body upload của part truyền cho item dưới dạng stream forward-only (không buffer); response của item ghi thẳng ra
  output thành một part rồi flush (không buffer), status riêng trong part.
- Lỗi xảy ra sau khi part response đã bắt đầu ghi: abort kết nối (client sẽ báo lỗi item đó và các item sau).
- Giới hạn: `MaxItems` (mặc định 20). Vì đọc stream không buffer nên chỉ biết vượt khi item thừa tới, lúc các item
  trước đã chạy: **mỗi item vượt nhận 413 `BATCH_TOO_LARGE` cấp item** (lệch so với dự định "cấp batch").
  Body mỗi item `MaxPartBodySize` mặc định 30 MiB (bằng giới hạn request mặc định của Kestrel), tính cả upload,
  null = không giới hạn; head `application/http` tối đa 64 KiB / 100 header, header part tối đa 16 KiB / 100 dòng;
  delimiter chỉ tính ở đầu dòng và theo sau là `--`, LWSP hoặc CRLF; tìm delimiter tuyến tính (không quét lại). `MaxRequestBodySize` nới giới hạn request cho riêng
  batch.
- Lỗi cấp batch (JSON `ApiErrorResponse`): không phải POST → 405, không phải `multipart/mixed` → 415, body hỏng trước
  khi có output → 400; các lỗi này dùng mã `VALIDATION_FAILED`.
- Không batch lồng: item trỏ vào chính `BatchPath` → item 400 `BATCH_NESTED_NOT_ALLOWED`.
- Whitelist tiền tố path (mặc định `api/`, rỗng = cho hết, so theo ranh giới segment); ngoài whitelist → item 403
  `BATCH_PATH_NOT_ALLOWED`. Target không phải path thường (`http://...`, `//...`, `\`, segment `.`/`..`, `%2E`/`%2F`/
  `%5C`) → item 400 `VALIDATION_FAILED`.
- Exception chưa ghi gì → item 500 `INTERNAL_ERROR` (exception wrapper chạy trong `next` thường đã xử lý trước).
- `X-Batch-Continue-On-Error: false` → sau item lỗi đầu tiên, các item còn lại trả 424 `BATCH_ITEM_SKIPPED`.
- RequestId con: `<batchId>:<itemId>` (đặt cho `GetRequestId()`, `TraceIdentifier` và header `X-Request-Id` của part).
- **Không atomic**: item đã chạy không rollback khi item sau lỗi.

## Generator client (đợt 3, đã làm: `Http.Generator`)

Chi tiết dùng ở [README của gói Http](../../src/TqkLibrary.Asp.ToolKit.Http/README.md).

- Cách bật (agent chọn theo brief 2026-12-19, chờ user xác nhận): người dùng tự khai báo
  `[GenerateApiClient(typeof(IXxx))] public partial class XxxClient : BaseApi` (hoặc lớp con của `BaseApi`, vd `ApiBase`
  của `Integration`) kèm constructor của mình. Lý do: constructor/`HttpClient`/lớp cha do app quyết định, generator
  không phải đoán. Attribute nằm ở gói `Http` (namespace `Http.Attributes`) vì generator đi cùng gói đó; `Contracts`
  giữ nguyên không biết gì về client.
- Lớp phải `partial`, top-level, không generic, kế thừa `BaseApi`. Nhiều attribute trên một lớp = cài nhiều contract;
  interface cha của contract cũng được cài (mỗi interface dùng `[ApiRoute]` của chính nó).
- Sinh ra: method public cho mỗi method contract (method lớp đã tự viết cùng tên + kiểu tham số thì bỏ qua), property
  `Requests` kiểu `XxxClientRequests`; mỗi factory tên = tên method bỏ hậu tố `Async`, tham số = tham số contract trừ
  `CancellationToken`, trả `ApiRequest<T>` / `ApiVoidRequest` / `ApiStreamRequest` (gói `Http`, namespace `Requests`).
  `ExecuteAsync(ct)` gửi riêng; `batch.Add(request)` (extension `Requests.Helpers.ApiRequestBatchExtensions`) trả
  `BatchResultHandle<T>` / `BatchVoidResultHandle` / `BatchStreamHandle`. Method stream cũng có factory (item stream tự
  dời xuống cuối batch).
- Gửi đi: route escape từng giá trị (`{*path}` giữ `/`, `{id?}`/`{id=5}` null thì bỏ đoạn), query bằng `UrlBuilder`
  (collection lặp key, null bỏ qua), header bằng `WithHeader` (collection nối `,`), body JSON (`WithJsonBody`, null thì
  không gửi body) hoặc `Stream` (`StreamContent` `application/octet-stream`, không dispose stream của người gọi).
  `ApiStatusCode` không ảnh hưởng client (mọi 2xx là thành công).
- Luật: `Helpers/ContractReader`, `BindingRules`, `RouteTemplate` của generator cài lại `ApiContractReader`,
  `ApiBindingRules`, `ApiRouteTemplate`; lỗi luật là diagnostic `TQKHTTP001`-`009` thay cho `ApiContractException`.
  Giới hạn riêng của client sinh ra: `TQKHTTP010` (chỉ `Task<Stream>`, không nhận lớp con), `TQKHTTP011` (tham số
  query/header/route kiểu phức tạp: server bind được nhưng client không biết trải thuộc tính), `TQKHTTP012` (ref/out),
  `TQKHTTP013`-`015` (lớp client), `TQKHTTP016` (attribute HTTP method tự định nghĩa).

## Luật contract và giới hạn

- Interface có `[ApiRoute("prefix")]` (tuỳ chọn); mỗi method có đúng một `[ApiGet|ApiPost|ApiPut|ApiPatch|ApiDelete(template?)]`.
  Template bắt đầu bằng `/` hoặc `~/` thì bỏ prefix.
- Trả `Task` hoặc `Task<T>`; khác thì `ApiContractException` khi đọc contract.
- Binding tường minh: `[ApiFromRoute]`, `[ApiFromQuery]`, `[ApiFromBody]`, `[ApiFromHeader(name?)]`.
- Binding mặc định: tên có trong template → route; kiểu phức tạp trên POST/PUT/PATCH → body; còn lại → query.
  Tối đa một body, GET không có body. `CancellationToken` bị bỏ qua.
- `Task<Stream>` → `ApiOperation.IsStreamResult`; body `Stream` → `HasStreamBody`. Cả hai là item stream trong batch.
- Status thành công qua `[ApiStatusCode(int)]` (mặc định 200).
- Logic nằm ở `ApiBindingRules` / `ApiRouteTemplate` / `ApiContractReader` của `Contracts`. Generator (netstandard2.0,
  làm việc trên `ITypeSymbol` chứ không phải `Type`) phải **cài lại đúng các luật này**; đổi luật thì sửa cả hai nơi và
  test chéo.

## Convention phía server (đợt 2, đã làm)

- `AddApiContracts()` đăng ký `IApplicationModelProvider` (Order -950: sau provider mặc định của MVC, trước
  `[ApiController]` kiểm attribute route và suy binding) thay vì `IApplicationModelConvention` như dự định, vì convention
  chạy sau khi `[ApiController]` đã ném lỗi "must be attribute routed".
- Interface là contract khi có `[ApiRoute]` hoặc có method mang `ApiGet`/`ApiPost`...; map method bằng
  `GetInterfaceMap`; route đặt tuyệt đối (không cộng `[Route]` của controller); action tự có route/method khác contract
  thì ném lúc khởi động; tham số `Stream` của body dùng binder đọc thẳng body.

## Câu hỏi còn mở

- ~~Whitelist header mặc định~~: chọn `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent` (mặc định do
  agent chọn theo brief, chờ user xác nhận).
- ~~Giới hạn kích thước part~~: chọn 30 MiB cho mỗi item, tính chung cả upload (mặc định do agent chọn, chờ user xác
  nhận).
- Phiên bản hoá contract (interface đổi tên/route) xử lý thế nào giữa client cũ và server mới?
