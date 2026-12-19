# TqkLibrary.Asp.ToolKit.Http

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http/README.md) · **Tiếng Việt**

Client HTTP cho envelope của `TqkLibrary.Asp.ToolKit.ViewModels`, thay cho gói ngoài `TqkLibrary.Http`.

- `BaseApi` + `RequestBuilder` + `UrlBuilder` (API fluent như `TqkLibrary.Http`); `CreateRequest()` public để code ngoài client tạo request. JSON dùng System.Text.Json (camelCase, bỏ null khi ghi), khớp `ViewModels.AspNetCore`.
- `ExecuteApiAsync<T>` / `ExecuteApiResponseAsync<T>` / `ExecuteApiVoidAsync` trong `Extensions.RequestBuilderApiExtensions`.
- `ApiException` có `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse`.
- HTTP/2: mặc định xin 2.0, tự hạ về 1.1 (`https://` thương lượng qua ALPN); `http://` vẫn 1.1, muốn h2c thì gọi `UseHttp2Cleartext()`. Muốn chạy song song thì `Task.WhenAll` các lời gọi thường.
- Batch `multipart/mixed`: `api.Batch()` → `Add(request)` → `.As<T>()` / `.AsResponse<T>()` / `.AsVoid()` / `.AsStream()` → `SendAsync()` trả `BatchResult` (phải dispose) → `GetResult()` / `GetResultAsync()` / `OpenAsync()`.
- Một batch một danh tính: item không mang `Authorization`/`Cookie` (request batch mang); `Add` ném lỗi nếu request có
  giá trị khác của batch. User khác nhau thì batch riêng.
  Item stream (body không phải JSON hoặc `AsStream()`) bị dời xuống cuối batch; đọc tuần tự, stream trước phải đọc hết hoặc dispose rồi mới đọc item sau.

- Generator client contract (đi kèm gói, không cần gói riêng): `[GenerateApiClient(typeof(IProductApi))] public partial class ProductClient : BaseApi { ctor }` → generator cài interface (route escape, query kể cả collection, header, body JSON hoặc `Stream`, `CancellationToken`) và thêm `client.Requests.Get(1)` trả `ApiRequest<T>` / `ApiVoidRequest` / `ApiStreamRequest`: `ExecuteAsync()` gửi riêng, `batch.Add(request)` trả handle đúng kiểu (method stream tự dời xuống cuối batch). Method lớp đã tự viết cùng chữ ký thì không sinh. Sai luật contract báo lỗi biên dịch `TQKHTTP001`-`016`.

Ví dụ đầy đủ ở README tiếng Anh; thiết kế ở [ContractHttpDesign-vi.md](../../Docs/designs/ContractHttpDesign-vi.md).
