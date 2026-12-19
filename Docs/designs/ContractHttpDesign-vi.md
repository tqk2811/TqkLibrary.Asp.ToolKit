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
    `InvalidOperationException` ghi rõ cả hai id ("read it to end or dispose it first"); dispose thì bỏ phần còn lại;
  - kết quả batch (`BatchResult`) là `IAsyncDisposable`/`IDisposable`, giữ `HttpResponseMessage`.
- **HTTP/2 chỉ là cấu hình transport** (user chốt 2026-12-19): request mặc định Version 2.0 +
  `RequestVersionOrLower`; handler mặc định bật `EnableMultipleHttp2Connections`. Muốn chạy song song thì
  `Task.WhenAll` các lời gọi thường; KHÔNG có chế độ batch "Parallel". Batch server vẫn có ích cho HTTP/1.1, proxy,
  thứ tự chạy, một lượt qua pipeline (auth, rate limit).
- Ngoài phạm vi: phụ thuộc giữa các item (`dependsOn`); ghi backlog.
- Chia đợt: đợt 1 = `Contracts` + `Http` (client, wire dùng chung) + chuyển `Integration`; đợt 2 = `Http.AspNetCore`
  (convention + endpoint batch); đợt 3 = `Http.Generator`.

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
| `Http.Generator` (đợt 3) | netstandard2.0, Roslyn | sinh `XxxClient : BaseApi, IXxx` và `XxxRequests` |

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

## Hành vi server (đợt 2, chưa làm)

- Chạy **tuần tự** theo thứ tự part nhận được; đọc part tiếp theo chỉ sau khi item trước xong.
- Mỗi item một DI scope riêng, một `HttpContext` con: chép `User` và header được phép (whitelist cấu hình, mặc định
  `Accept-Language`; xác thực dùng `User` của batch).
- Body upload của part truyền cho item dưới dạng stream forward-only (không buffer); response của item ghi thẳng ra
  output thành một part rồi flush (không buffer), status riêng trong part.
- Lỗi xảy ra sau khi part response đã bắt đầu ghi: abort kết nối (client sẽ báo lỗi item đó và các item sau).
- Giới hạn: `MaxItems` (mặc định 20, vượt → 413 `BATCH_TOO_LARGE` cấp batch), giới hạn kích thước mỗi part.
- Không batch lồng: item trỏ vào chính `BatchPath` → item lỗi `BATCH_NESTED_NOT_ALLOWED`.
- Whitelist tiền tố path (mặc định `api/`); ngoài whitelist → item lỗi `BATCH_PATH_NOT_ALLOWED`.
- `X-Batch-Continue-On-Error: false` → sau item lỗi đầu tiên, các item còn lại trả 424 `BATCH_ITEM_SKIPPED`.
- RequestId con: `<batchId>:<itemId>`.
- **Không atomic**: item đã chạy không rollback khi item sau lỗi.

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

## Câu hỏi còn mở

- Whitelist header mặc định gồm những gì ngoài `Accept-Language`?
- Giới hạn kích thước part mặc định là bao nhiêu, và có tính riêng cho part upload không?
- Phiên bản hoá contract (interface đổi tên/route) xử lý thế nào giữa client cũ và server mới?
