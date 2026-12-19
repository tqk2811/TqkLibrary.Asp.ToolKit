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
- **Các item trong batch ĐỘC LẬP** (user chốt 2026-12-19): batch không hứa thứ tự hay phụ thuộc giữa các item, coi
  như chạy song song. Việc phụ thuộc nhau (upload file rồi gắn metadata) phải gọi riêng. Server chạy thế nào (song song,
  scope riêng) là chi tiết cài đặt, không phải hợp đồng.
- **Server chạy item song song rồi trả cùng lúc** (user chốt 2026-12-19, thay cho "chạy tuần tự"): đọc part theo thứ
  tự trên dây, part có body nhỏ (≤ `MaxBufferedRequestSize`) được buffer và chạy ngay thành task riêng (tối đa
  `MaxConcurrency`); part upload (body dài hơn) chạy với stream của part, part sau chỉ đọc khi upload đã đọc hết. Response
  JSON/lỗi được buffer; download dừng ở **cổng** tại lần ghi body đầu. Một writer chạy cạnh vòng đọc ghi part đã buffer
  ngay khi item xong và không có item nào đang stream (agent sửa 2026-12-19 theo review, thay cho "ghi khi mọi item
  xong": giữ part tới cuối tốn tới `MaxItems` × 1 MiB bộ nhớ); thả từng download một, mỗi cái stream thẳng part của nó.
  Xem mục "Thứ tự trong batch".
- **Batch có hỗ trợ stream** cả download (`Task<Stream>`) lẫn upload (body `Stream`) (user chốt 2026-12-19):
  - client **chỉ dời item upload** (body stream) xuống cuối request, giữ thứ tự Add giữa chúng; item JSON/form và
    download giữ thứ tự Add (user chốt 2026-12-19, thay cho "dời mọi item stream xuống cuối"); part response ghép với
    handle theo `Content-ID`, không theo vị trí;
  - kết quả JSON/upload đọc theo thứ tự nào cũng được khi part đã tới (part JSON đi qua trong lúc tìm item khác được
    buffer, giới hạn `MaxBufferedPartSize`); download đọc tuần tự với nhau theo thứ tự trên dây: download đang đứng
    trước chưa đọc hết/dispose/`Skip()` mà đụng item sau nó thì `InvalidOperationException` ("read it to end, dispose
    it, or call Skip()"); dispose thì bỏ phần còn lại (xả tối đa `MaxDrainBytes`, chỉ khi còn item chưa đọc; quá thì
    bỏ phần còn lại của batch, mọi item chưa đọc lỗi);
  - `Skip()` trên `BatchItemHandle`/`BatchStreamHandle`/handle kết quả (user chốt 2026-12-19): đánh dấu bỏ item, gọi
    trước hay sau `SendAsync` đều được; tới lượt (hoặc ngay nếu đang là item hiện tại) thì body bị đọc bỏ không cần mở,
    item sau đọc được; xả tối đa `MaxDrainBytes` như dispose (agent sửa 2026-12-19 theo review, thay cho "xả hết"); `OpenAsync`/`GetResult` sau `Skip()` ném `InvalidOperationException`; stream đã mở thì không
    `Skip()` được, dispose để bỏ;
  - chỉ body thật sự là stream (`StreamContent`, multipart, body `Stream` của contract) mới là upload bị dời xuống
    cuối; body đã buffer (`FormUrlEncodedContent`, `StringContent`, `ByteArrayContent`) giữ vị trí như JSON (user chốt
    2026-12-19);
  - kết quả batch (`BatchResult`) là `IAsyncDisposable`/`IDisposable`, giữ `HttpResponseMessage`.
- **HTTP/2 chỉ là cấu hình transport** (user chốt 2026-12-19): request mặc định Version 2.0 +
  `RequestVersionOrLower`; handler mặc định bật `EnableMultipleHttp2Connections`. Muốn chạy song song thì
  `Task.WhenAll` các lời gọi thường; KHÔNG có chế độ batch "Parallel" riêng. Batch server vẫn có ích cho HTTP/1.1,
  proxy, một lượt qua pipeline (auth, rate limit).
- **Một batch một danh tính** (user chốt 2026-12-19): item dùng `User` của batch; `Authorization` và `Cookie` LUÔN
  kế thừa (không bỏ được khỏi `InheritedHeaders`); part tự mang `Authorization`/`Cookie` → item 400
  `VALIDATION_FAILED`; client không chép hai header này vào part, request có giá trị khác của batch → ném lỗi ở `Add`
  và kiểm lại ở `SendAsync` (token có thể đổi sau `Add`; header do `OnBeforeRequestAsync`/`CookieContainer` thêm sau
  thì client không thấy, server vẫn chặn).
  User khác nhau dùng batch riêng.
- **Mặc định batch server** (user chốt 2026-12-19, đổi được qua `TqkBatchOptions`): `InheritedHeaders` =
  `Authorization`, `Cookie` (luôn có) + `Accept-Language`, `Accept`, `User-Agent` (đổi được); `MaxPartBodySize` 30 MiB;
  `MaxItems` 20; `AllowedPathPrefixes` `api/`. Thêm (agent chọn 2026-12-19, user giữ mặc định): `MaxConcurrency` 8,
  `MaxPendingStreams` 8 (đổi từ 4 ngày 2026-12-19 khi thành giới hạn cứng, xem "Thứ tự trong batch"), `PendingStreamTimeout` 30 s, `MaxBufferedRequestSize` 64 KiB, `MaxBufferedResponseSize` 1 MiB;
  client `MaxBufferedPartSize` 32 MiB, `MaxDrainBytes` 1 MiB.
- Ngoài phạm vi: phụ thuộc giữa các item (`dependsOn`); ghi backlog.
- Chia đợt: đợt 1 = `Contracts` + `Http` (client, wire dùng chung) + chuyển `Integration`; đợt 2 = `Http.AspNetCore`
  (convention + endpoint batch); đợt 3 = `Http.Generator` (đã làm).

## Thứ tự trong batch

Hợp đồng: các item độc lập, không có thứ tự. Phần dưới chỉ mô tả cài đặt hiện tại.

Ví dụ (user đưa 2026-12-19): Add 1 upload, 2 JSON, 3 download, 4 JSON.

| Bước | Thứ tự | Vì sao |
| --- | --- | --- |
| Request trên dây | 2, 3, 4, 1 | client chỉ dời upload xuống cuối |
| Chạy | 2, 3, 4 song song; 1 khi tới part của nó | body nhỏ được buffer nên item chạy ngay; upload đọc thẳng từ dây |
| Item 3 | chạy tới lần ghi body đầu rồi dừng ở cổng | download không buffer |
| Response trên dây | 2, 4, 1 (theo thứ tự xong), rồi 3 | part đã buffer ghi ngay khi xong, download thả khi mọi item xong hoặc chờ |

- Cổng (`BatchItemGate`): response không phải JSON (`application/json`, `application/problem+json`, `+json`) dừng ở
  lần ghi/flush body đầu; response JSON vượt `MaxBufferedResponseSize` cũng chuyển sang dừng ở cổng (phần đã buffer ghi
  trước khi stream tiếp), không bị cắt. Response không có body thì buffer.
- Writer (`PumpAsync`) là nơi duy nhất ghi part hoặc thả item ở cổng. Nó ghi part đã buffer khi không có item nào đang
  stream, và thả một item đang chờ khi: (1) item đó là upload chưa đọc hết body; (2) vòng đọc đang chờ chỗ dưới
  `MaxPendingStreams`; (3) đã đọc hết part và mọi item xong hoặc đang chờ.
- Upload chạm cổng trước khi đọc hết body (agent sửa 2026-12-19 theo review): vòng đọc chỉ đọc part sau khi upload
  đọc hết body hoặc chạy xong, không bao giờ đọc song song với item; upload đó được thả ngay (sau các part đã xong) để
  stream response trong lúc đọc tiếp body. Trước đây vòng đọc đi tiếp và xả mất body của upload (cắt im lặng).
- Item dừng ở cổng không chiếm chỗ `MaxConcurrency`. `MaxPendingStreams` là giới hạn CỨNG (agent sửa 2026-12-19 theo
  review, trước là mềm): item sau chỉ bắt đầu khi số item đang dở (chạy, chờ cổng, đang stream) nhỏ hơn giới hạn, vì
  chỉ item đang dở mới có thể chạm cổng; trong lúc chờ, writer thả một item để có chỗ. Đặt nhỏ hơn `MaxConcurrency` thì
  cũng giảm số item chạy cùng lúc; mặc định đổi 4 → 8 cho bằng `MaxConcurrency`.
- `PendingStreamTimeout` đo thời gian batch KHÔNG tiến triển, không phải thời gian item chờ (agent sửa 2026-12-19 theo
  review: hai download 40 s thì cái sau từng bị 504): mỗi part được ghi và mỗi item được thả chạy xong đặt lại đồng hồ
  của mọi item đang chờ; đồng hồ dừng trong lúc một item đang stream (`BatchGateClock`). Quá hạn thì item nhận part 504
  `INTERNAL_ERROR` (head chưa ghi nên thay được bằng part lỗi).
- Body batch hỏng (multipart sai, `IOException`, `BadHttpRequestException` vì vượt `MaxRequestBodySize`) lúc đọc part,
  head part hay phần body được buffer: chưa ghi gì thì 400 cho cả batch (chờ item đang chạy xong), đã ghi thì abort
  kết nối.
- Lỗi (exception, `HttpContext.Abort()`) trước khi byte nào của item lên dây → part lỗi 500; lỗi sau khi part đã lên
  dây (download đã được thả) → abort kết nối.
- Rủi ro: item chờ ở cổng giữ DI scope và mọi thứ nó đang giữ (lock, transaction) tới khi được thả; item khác cùng batch
  chờ lock đó sẽ làm trễ cả batch tới timeout. Đừng giữ lock qua lần ghi body đầu của download.
- `ContinueOnError = false`: sau item lỗi đầu tiên, item chưa chạy nhận 424 `BATCH_ITEM_SKIPPED`, item đang chạy vẫn
  chạy xong. Item dừng ở cổng với status >= 400 tính là lỗi ngay lúc chạm cổng (trước khi trả chỗ `MaxConcurrency`).
- Client đọc: `SendAsync` đọc các part JSON tới trước download đầu tiên; hủy (`CancellationToken`) lúc đang chờ giữa
  hai part hoặc trong head part thì batch vẫn đọc tiếp được (reader đọc head bằng con trỏ riêng, xong mới chốt); hủy
  giữa body JSON thì mọi item chưa đọc lỗi (với HTTP/1.1, `HttpClient` có thể đóng kết nối khi hủy). `BatchResult`
  không thread-safe: hai lượt đọc cùng lúc → `InvalidOperationException`.
- `OnBeforeRequestAsync`/`OnAfterRequestAsync` chạy một lần cho request batch, không chạy từng item.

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

Response (HTTP 200 khi bản thân batch hợp lệ), part theo thứ tự của server (xem "Thứ tự trong batch"), ghép bằng
`Content-ID`:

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
| `Http.AspNetCore.Analyzers` | netstandard2.0, Roslyn 4.13 | không phải gói riêng: dll nằm trong `analyzers/dotnet/cs` của gói `Http.AspNetCore`; báo lỗi TQKASP001-006 khi controller khai khác contract |
| `Http.Generator` (đợt 3, đã làm) | netstandard2.0, Roslyn 4.13 | không phải gói riêng: dll nằm trong `analyzers/dotnet/cs` của gói `Http`; cài interface contract lên lớp `partial` và sinh `XxxRequests` |

## API client (gói `Http`)

- `BaseApi`: `CreateRequest()` (public, cho code sinh ra) / `Build()` (protected virtual), `SetBearerToken`,
  `BatchPath`, `Batch()`, `JsonSerializerOptions`, `HttpVersion`, `HttpVersionPolicy`, `UseHttp2Cleartext()`.
- `RequestBuilder`: fluent như bản cũ; `ToBatchPart(id)` xuất part không gửi (body không phải JSON → item stream).
- Unwrap envelope: `ExecuteApiAsync<T>`, `ExecuteApiResponseAsync<T>`, `ExecuteApiVoidAsync`.
- `ApiException`: thêm `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse` (không có thì lấy `X-Request-Id`).
- Batch: `api.Batch()` → `BatchBuilder.Add(request)` → `BatchItemHandle` → `.As<T>()` / `.AsResponse<T>()` /
  `.AsVoid()` / `.AsStream()` (phải gọi trước khi gửi) → `SendAsync(ct)` trả `BatchResult`.
  - Item JSON tới trước download đầu tiên được đọc xong trong `SendAsync`: `GetResult()` đồng bộ dùng được, thứ tự nào
    cũng được.
  - Item tới sau một download: `GetResultAsync()`; `BatchStreamHandle.OpenAsync()` trả stream gắn với kết nối.
  - Gọi `AsStream()` sau `As<T>()` (hoặc ngược lại) → `InvalidOperationException`; `OpenAsync` lần hai báo "already
    opened".
  - Lỗi cấp batch ném ở `SendAsync`; lỗi từng item ném `ApiException` khi lấy kết quả.
  - Kết nối đứt giữa chừng một part: item đó và mọi item sau đều lỗi cùng một `ApiException`.

## Hành vi server (đợt 2, đã làm: gói `Http.AspNetCore`)

Chi tiết dùng và ghi chú host (IIS, Cloudflare) ở [README của gói](../../src/TqkLibrary.Asp.ToolKit.Http.AspNetCore/README.md).


- Chạy **song song** (tối đa `MaxConcurrency`), xem "Thứ tự trong batch". Item đọc request batch qua một bản chụp lấy
  trước khi chạy (đọc `HttpContext` lười tạo feature, không thread-safe).
- `UseTqkBatch` đặt sau `UseTqkRequestId`, TRƯỚC exception wrapper/routing/auth; item chạy qua phần pipeline phía sau
  (`next`) với `HttpContext` con dựng từ `FeatureCollection` mới (chỉ dùng chung feature kết nối/TLS;
  `IHttpBodyControlFeature` và `IHttpRequestLifetimeFeature` riêng từng item). Middleware đặt TRƯỚC `UseTqkBatch` (rate limit, CORS, log) chạy MỘT lần cho cả batch;
  routing/auth đã chạy trên request batch thì ghi cảnh báo một lần.
- Mỗi item một DI scope riêng, một `HttpContext` con: header được phép kế thừa từ batch (whitelist cấu hình, mặc định
  `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent`; header của part thắng, trừ `Host` và header
  hop-by-hop `Connection`, `Transfer-Encoding`, `Expect`, `Upgrade`, `Keep-Alive`, `TE`, `Trailer`, `Proxy-*` bị bỏ).
  Xác thực **chạy lại từng item** từ header kế thừa (auth middleware đứng sau batch); `User` khởi đầu bằng `User` của
  batch. Danh tính: xem "Một batch một danh tính" ở tóm tắt.
- Part JSON ghi ngay khi xong; download chờ ở cổng tới khi mọi item xong hoặc chờ (hoặc để có chỗ): item JSON chậm làm
  trễ download; download client đọc chậm làm trễ mọi part sau nó. Response batch đã bắt đầu thì status ngoài luôn 200.
- Feature con giống Kestrel: `IHttpMaxRequestBodySizeFeature` riêng mỗi item (khởi đầu `MaxPartBodySize`, chỉ đọc khi
  đã đọc body) để `[RequestSizeLimit]` có tác dụng; đọc/ghi đồng bộ theo `AllowSynchronousIO`; status/header chỉ đọc
  sau khi bắt đầu ghi; hoàn tất item thì complete `PipeWriter`; head part response không có `Content-Length` (boundary
  đóng khung body). Không hỗ trợ trailer/upgrade/WebSocket. `IHttpContextAccessor` trỏ vào item trong luồng async của
  chính item, xoá khi item xong. Item chạy với `ExecutionContext` trống (`SuppressFlow`), chỉ mang `Activity.Current` và
  culture sang (agent sửa 2026-12-19 theo review): setter của `HttpContextAccessor` xoá holder dùng chung chảy theo
  `ExecutionContext`, nên gán trong luồng chép từ batch làm request batch mất `HttpContext`.
- Body part ≤ `MaxBufferedRequestSize` được buffer (cấp theo `Content-Length`, không có thì nới dần từ 4 KiB, không cấp
  sẵn cả `MaxBufferedRequestSize` cho mỗi item); dài hơn là upload, truyền cho item dưới dạng stream forward-only.
  Response JSON buffer, download stream thẳng sau khi được thả ở cổng.
- Lỗi xảy ra sau khi part response đã lên dây: abort kết nối (client sẽ báo lỗi item đó và các item chưa đọc).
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
- `X-Batch-Continue-On-Error: false` → sau item lỗi đầu tiên, các item chưa chạy trả 424 `BATCH_ITEM_SKIPPED`.
- RequestId con: `<batchId>:<itemId>` (đặt cho `GetRequestId()`, `TraceIdentifier` và header `X-Request-Id` của part).
- **Không atomic**: item đã chạy không rollback khi item sau lỗi.

## Generator client (đợt 3, đã làm: `Http.Generator`)

Chi tiết dùng ở [README của gói Http](../../src/TqkLibrary.Asp.ToolKit.Http/README.md).

- Cách bật (user chốt 2026-12-19): người dùng tự khai báo
  `[GenerateApiClient(typeof(IXxx))] public partial class XxxClient : BaseApi` (hoặc lớp con của `BaseApi`, vd `ApiBase`
  của `Integration`) kèm constructor của mình. Lý do: constructor/`HttpClient`/lớp cha do app quyết định, generator
  không phải đoán. Attribute nằm ở gói `Http` (namespace `Http.Attributes`) vì generator đi cùng gói đó; `Contracts`
  giữ nguyên không biết gì về client.
- Lớp phải `partial`, top-level, không generic, kế thừa `BaseApi`. Nhiều attribute trên một lớp = cài nhiều contract;
  interface cha của contract cũng được cài (mỗi interface dùng `[ApiRoute]` của chính nó).
- API công khai chỉ có hai dạng (user chốt 2026-12-19): `await client.XxxAsync(...)` (gọi một lần) và batch có kiểu
  `var batch = client.Batch(); var g = batch.Xxx(...);`. Không còn `client.Requests` công khai; cần thêm header thì tự
  dựng bằng `BaseApi.CreateRequest()`.
- Sinh ra: method public cho mỗi method contract (method lớp đã tự viết cùng tên + kiểu tham số, hoặc cài tường minh
  `IXxx.Method`, thì bỏ qua); lớp `XxxBatch : BatchBuilder` với một method cho mỗi method contract, tên = tên method bỏ
  hậu tố `Async` (user chốt 2026-12-19: chúng chỉ dựng request, `SendAsync` mới gửi), tham số = tham số contract trừ
  `CancellationToken`, thêm item và trả ngay `BatchResultHandle<T>` / `BatchVoidResultHandle` / `BatchStreamHandle`;
  `Add(...)` chung vẫn dùng được. Lớp client có `public new XxxBatch Batch()` / `Batch(string)` che `BaseApi.Batch()`.
  Factory request là static trong lớp ẩn `__Xxx_Requests` (internal, `EditorBrowsable(Never)`), dùng chung cho method
  client và batch; biến cục bộ có tiền tố `__tqk_` để không đụng tên tham số.
- Gửi đi: route escape từng giá trị (`{*path}` giữ `/`, `{id?}`/`{id=5}` null thì bỏ đoạn), query bằng `UrlBuilder`
  (collection lặp key, null bỏ qua), header bằng `WithHeader` (collection nối `,`), body JSON (`WithJsonBody`, null thì
  không gửi body) hoặc `Stream` (`StreamContent` `application/octet-stream`, không dispose stream của người gọi).
  `ApiStatusCode` không ảnh hưởng client (mọi 2xx là thành công).
- Luật: `Helpers/ContractReader`, `BindingRules`, `RouteTemplate` của generator cài lại `ApiContractReader`,
  `ApiBindingRules`, `ApiRouteTemplate`; lỗi luật là diagnostic `TQKHTTP001`-`009` thay cho `ApiContractException`.
  Giới hạn riêng của client sinh ra: `TQKHTTP010` (chỉ `Task<Stream>`, không nhận lớp con), `TQKHTTP011` (tham số
  query/header/route kiểu phức tạp: server bind được nhưng client không biết trải thuộc tính), `TQKHTTP012` (ref/out),
  `TQKHTTP013`-`015` (lớp client), `TQKHTTP016` (attribute HTTP method tự định nghĩa), `TQKHTTP017` (hai method cùng
  tên batch và cùng kiểu tham số), `TQKHTTP018` (cùng method ở hai contract nhưng khác route); cảnh báo `TQKHTTP019`
  (lớp đã có member `Batch`: không sinh `Batch()`), `TQKHTTP020` (tên method batch trùng member của `BatchBuilder`, vd
  `CountAsync`: không sinh method batch).
- `[GenerateApiClient]` trên nhiều khai báo partial của cùng lớp: sinh một lần (khai báo đầu tiên theo thứ tự cú pháp
  gom hết). Giá trị mặc định `double.NaN`/`Infinity` và `decimal` (hậu tố `m`) sinh đúng cú pháp.
- Giá trị route `.`/`..` (cả segment của catch-all) → `ArgumentException` (làm đổi path).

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

### Controller khai khác contract là lỗi (user chốt 2026-12-19)

- Controller được khai lặp lại đúng contract (thừa nhưng khớp thì cho phép), khai khác là **lỗi** ở hai tầng:
  - Khởi động: `ApiContractApplicationModelProvider` gom mọi chỗ lệch của app rồi ném một `ApiContractException`
    (thay cho `InvalidOperationException` trước đây), mỗi dòng ghi controller, action, member interface, giá trị
    contract và giá trị controller.
  - Build: `DiagnosticAnalyzer` trong project `Http.AspNetCore.Analyzers`, đóng vào gói `Http.AspNetCore`, báo lỗi
    (Error) cùng các trường hợp: `TQKASP001` `[Route]` controller, `TQKASP002` route action, `TQKASP003` HTTP method,
    `TQKASP004` nguồn binding, `TQKASP005` tên binding, `TQKASP006` status 2xx.
- Luật chi tiết (agent chọn theo brief, ghi ở README của `Http.AspNetCore`):
  - `[Route]` ở controller phải không có hoặc bằng prefix `[ApiRoute]` của **mọi** contract controller cài (contract
    không prefix thì không được có). Route contract vẫn đặt tuyệt đối nên `[Route]` controller không còn tác dụng
    với action contract; luật này chặn hiểu nhầm là nó được cộng vào.
  - Route action (cộng `[Route]` controller như MVC) so không phân biệt hoa thường, bỏ `/` đầu cuối; token
    `[controller]`/`[action]` không thay, tính là lệch.
  - HTTP method: mọi method khai (kể cả `[AcceptVerbs]` nhiều method) phải đúng method contract.
  - Binding: `[From*]` phải cùng nguồn với contract (tường minh hoặc suy theo `ApiBindingRules`); `Name` (trừ body)
    phải bằng tên contract, không phân biệt hoa thường. Tham số contract bỏ qua (`CancellationToken`) không kiểm.
  - Status: chỉ `[ProducesResponseType]` mã 2xx khác `[ApiStatusCode]` (mặc định 200) là lệch; mã lỗi và kiểu
    response không kiểm (envelope đổi kiểu thật nên so kiểu dễ báo nhầm).
  - Attribute không định tuyến (`[Authorize]`, filter) không đụng tới.
- Analyzer dùng chung source với generator (linked file `BindingRules.cs`, `RouteTemplate.cs`, `ParameterSource.cs`,
  `RouteSegment.cs`) để luật binding mặc định không lệch giữa generator và analyzer; bản reflection vẫn là
  `ApiBindingRules` của `Contracts`.
- Analyzer nhận controller giống `ControllerFeatureProvider` (public, không abstract, không generic, tên kết thúc
  `Controller` hoặc có `[Controller]` trong cây kế thừa, không `[NonController]`); bỏ qua cài tường minh,
  `[NonAction]`, method không public. Attribute của method override được gộp từ method cha (MVC đọc inherit).

## Câu hỏi còn mở

- ~~Whitelist header mặc định~~: chọn `Authorization`, `Cookie`, `Accept-Language`, `Accept`, `User-Agent` (mặc định do
  agent chọn theo brief, chờ user xác nhận).
- ~~Giới hạn kích thước part~~: chọn 30 MiB cho mỗi item, tính chung cả upload (mặc định do agent chọn, chờ user xác
  nhận).
- Phiên bản hoá contract (interface đổi tên/route) xử lý thế nào giữa client cũ và server mới?
