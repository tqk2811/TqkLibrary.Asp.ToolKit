# Thiết kế Contract HTTP và batch request

Thiết kế thay `TqkLibrary.Http` bằng client trong repo, thêm interface contract dùng chung giữa controller ASP và bên
gọi, và batch request. Người đọc: người viết/duy trì các gói `Http`, `Contracts`, `Http.AspNetCore`, `Http.Generator`.
Code thắng tài liệu: thấy lệch thì sửa tài liệu theo code hoặc ghi backlog ([Backlog-vi.md](../Backlog-vi.md)).

## Tóm tắt quyết định (đã chốt 2026-12-19)

- JSON dùng **Newtonsoft.Json** ở client; envelope batch là JSON (không dùng `multipart/mixed`).
- Attribute contract là của thư viện, tiền tố `Api` (`ApiGet`, `ApiFromBody`…) để không đụng tên attribute ASP.
  **Không phụ thuộc `Microsoft.AspNetCore.Mvc.Core`** ở `Contracts` và client (user chốt 2026-12-19).
- Interface contract: method trả `Task` hoặc `Task<T>`; `CancellationToken` là tham số được phép nhưng không gửi đi.
- Batch: N request trong một `HttpRequestMessage`, mỗi item có kết quả/lỗi riêng; server tự gọi controller theo path.
- Stream/file: method contract trả `Task<Stream>` (hoặc `byte[]`) được phép cho **lời gọi đơn**, nhưng **cấm đưa vào
  batch**: generator không sinh factory `XxxRequests` cho method đó (lỗi lúc biên dịch), còn `BatchBuilder` phía client
  và endpoint batch phía server từ chối item không phải JSON lúc chạy với thông báo rõ (user chốt 2026-12-19).
  Hỗ trợ stream đầy đủ (upload/download trong contract) để backlog.
- Ngoài phạm vi: phụ thuộc giữa các item (`dependsOn`), file/stream trong batch; ghi backlog.
- Chia đợt: đợt 1 = `ViewModels.Batch` + `Contracts` + `Http` + chuyển `Integration`; đợt 2 = `Http.AspNetCore`;
  đợt 3 = `Http.Generator`.

## Định dạng wire

Request: `POST {BatchPath}` (mặc định `api/$batch`), `Content-Type: application/json`.

```json
{
  "continueOnError": true,
  "items": [
    { "id": "1", "method": "GET", "path": "api/users/5?expand=roles" },
    { "id": "2", "method": "POST", "path": "api/orders", "headers": { "Accept-Language": ["vi"] },
      "body": { "productId": 3 } }
  ]
}
```

Response (HTTP 200 khi bản thân batch hợp lệ):

```json
{
  "requestId": "req_abc",
  "items": [
    { "id": "1", "status": 200, "body": { "requestId": "req_abc:1", "data": { "id": 5 } } },
    { "id": "2", "status": 404, "body": { "requestId": "req_abc:2", "error": { "code": "NOT_FOUND", "message": "..." } } }
  ]
}
```

- `path` là đường dẫn tương đối kèm query, không có scheme/host.
- `headers` là `Dictionary<string, string[]>`, tuỳ chọn; tên header so khớp không phân biệt hoa thường (resolver camelCase của Newtonsoft mặc định đổi cả key dictionary, vd `accept-Language`).
- `body` của item request là JSON tuỳ ý; `body` của item response là đúng envelope của lời gọi đơn
  (`ApiResponse<T>` hoặc `ApiErrorResponse`), có thể vắng với 204.
- Kiểu .NET: `BatchRequest`, `BatchRequestItem`, `BatchResponse`, `BatchResponseItem` trong
  `TqkLibrary.Asp.ToolKit.ViewModels.Batch`. `Body` khai báo `object?` để ViewModels không phụ thuộc thư viện JSON:
  Newtonsoft đọc ra `JToken`, System.Text.Json đọc ra `JsonElement`.
- Lỗi cấp batch (body sai, quá `MaxItems`, batch lồng…) trả status lỗi với `ApiErrorResponse` như lời gọi đơn.
- Mã lỗi mới trong `ApiErrorCodes`: `BATCH_TOO_LARGE`, `BATCH_NESTED_NOT_ALLOWED`, `BATCH_PATH_NOT_ALLOWED`,
  `BATCH_ITEM_SKIPPED`, `BATCH_ITEM_NOT_JSON`.

## Bố cục gói

| Gói | Phụ thuộc | Nội dung |
| --- | --- | --- |
| `ViewModels` | không | envelope + `ViewModels.Batch` |
| `Contracts` | không (không ASP) | attribute `Api*`, luật binding, đọc contract bằng reflection |
| `Http` | ViewModels, Newtonsoft, Logging.Abstractions | `BaseApi`, `RequestBuilder`, `UrlBuilder`, `ApiException`, handler cookie/redirect, unwrap envelope, batch client |
| `Integration` | Http | typed HttpClient factory, download/post, cookie persistence, `ApiBase` |
| `Http.AspNetCore` (đợt 2) | Contracts, ViewModels.AspNetCore | convention MVC chép route/binding từ interface sang controller, endpoint batch |
| `Http.Generator` (đợt 3) | netstandard2.0, Roslyn | sinh `XxxClient : BaseApi, IXxx` và `XxxRequests` |

## API client (gói `Http`)

- `BaseApi`: `CreateRequest()` (public, dùng được từ code sinh ra) / `Build()` (protected virtual),
  `SetBearerToken`, `BatchPath` (mặc định `api/$batch`), `Batch()`, `JsonSerializerSettings` mặc định camelCase bỏ null.
- `RequestBuilder`: fluent như bản cũ; `ToBatchItem(id)` xuất item không gửi (chỉ cho body JSON; content khác ném
  `InvalidOperationException`; URL tuyệt đối ngoài `BaseAddress` cũng ném).
- Unwrap envelope: `ExecuteApiAsync<T>`, `ExecuteApiResponseAsync<T>`, `ExecuteApiVoidAsync`.
- `ApiException`: thêm `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse` (lấy `X-Request-Id` nếu body không có).
- Batch: `api.Batch()` → `BatchBuilder.Add(requestBuilder)` → `BatchItemHandle`; `.As<T>()`, `.AsResponse<T>()`,
  `.AsVoid()` trả handle có `GetResult()`. `SendAsync(ct)` gửi một request; lỗi cấp batch ném ở `SendAsync`, lỗi từng
  item ném `ApiException` ở `GetResult()`. `As<Stream>()`/`As<byte[]>()` ném `NotSupportedException`.

## Hành vi server (đợt 2)

- Chạy **tuần tự** mặc định, theo thứ tự `items`.
- Mỗi item một DI scope riêng, một `HttpContext` con: chép `User` và các header được phép (whitelist cấu hình,
  mặc định `Accept-Language`, `Authorization` dùng `User` của batch).
- `MaxItems` (mặc định 20); vượt thì lỗi cấp batch `BATCH_TOO_LARGE` (413).
- Không batch lồng: item trỏ vào chính `BatchPath` thì item lỗi `BATCH_NESTED_NOT_ALLOWED`.
- Whitelist tiền tố path (mặc định `api/`); ngoài whitelist → item lỗi `BATCH_PATH_NOT_ALLOWED`.
- `ContinueOnError` (mặc định `true`); `false` thì sau item lỗi đầu tiên các item còn lại trả 424 `BATCH_ITEM_SKIPPED`.
- RequestId con: `<batchId>:<itemId>`.
- **Không atomic**: item đã chạy không rollback khi item sau lỗi.
- Response không phải JSON (file/stream) → item lỗi `BATCH_ITEM_NOT_JSON`.

## Luật contract và giới hạn

- Interface có `[ApiRoute("prefix")]` (tuỳ chọn); mỗi method có đúng một `[ApiGet|ApiPost|ApiPut|ApiPatch|ApiDelete(template?)]`.
  Template bắt đầu bằng `/` thì bỏ prefix.
- Trả `Task` hoặc `Task<T>`; method khác ném `ApiContractException` khi đọc contract.
- Binding tường minh: `[ApiFromRoute]`, `[ApiFromQuery]`, `[ApiFromBody]`, `[ApiFromHeader(name?)]`.
- Binding mặc định: tên có trong template → route; kiểu phức tạp trên POST/PUT/PATCH → body; còn lại → query.
  Tối đa một tham số body. `CancellationToken` bị bỏ qua (không gửi).
- Status thành công qua `[ApiStatusCode(int)]` (mặc định 200; `Task` không kết quả gợi ý 204 nhưng envelope vẫn được phép).
- Logic nằm ở `ApiBindingRules` / `ApiRouteTemplate` / `ApiContractReader` của `Contracts`. Generator (netstandard2.0,
  làm việc trên `ITypeSymbol` chứ không phải `Type`) phải **cài lại đúng các luật này**; đổi luật thì sửa cả hai nơi và
  test chéo.

## Câu hỏi còn mở

- Server có chạy song song các item GET không (tuỳ chọn `MaxParallelism`)?
- Whitelist header mặc định gồm những gì ngoài `Accept-Language`?
- Item response có cần trả `headers` (vd `Location`, `ETag`) không, hay chỉ status + body?
- Phiên bản hoá contract (interface đổi tên/route) xử lý thế nào giữa client cũ và server mới?
