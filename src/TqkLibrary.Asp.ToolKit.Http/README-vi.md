# TqkLibrary.Asp.ToolKit.Http

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http/README.md) · **Tiếng Việt**

Client HTTP cho envelope của `TqkLibrary.Asp.ToolKit.ViewModels`, thay cho gói ngoài `TqkLibrary.Http`.

- `BaseApi` + `RequestBuilder` + `UrlBuilder` (API fluent như `TqkLibrary.Http`); `CreateRequest()` public để code ngoài client tạo request. JSON dùng System.Text.Json (camelCase, bỏ null khi ghi), khớp `ViewModels.AspNetCore`.
- `ExecuteApiAsync<T>` / `ExecuteApiResponseAsync<T>` / `ExecuteApiVoidAsync` trong `Extensions.RequestBuilderApiExtensions`.
- `ApiException` có `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse`.
- HTTP/2: mặc định xin 2.0, tự hạ về 1.1 (`https://` thương lượng qua ALPN); `http://` vẫn 1.1, muốn h2c thì gọi `UseHttp2Cleartext()`. Muốn chạy song song thì `Task.WhenAll` các lời gọi thường.
- Batch `multipart/mixed`: `api.Batch()` → `Add(request)` → `.As<T>()` / `.AsResponse<T>()` / `.AsVoid()` / `.AsStream()` → `SendAsync()` trả `BatchResult` (phải dispose) → `GetResult()` / `GetResultAsync()` / `OpenAsync()`.
- Các item ĐỘC LẬP: batch không hứa thứ tự hay phụ thuộc giữa chúng (server chạy song song), không atomic. Việc phụ thuộc nhau (upload rồi gắn metadata) phải gọi riêng.
- Một batch một danh tính: item không mang `Authorization`/`Cookie` (request batch mang); `Add` và `SendAsync` ném lỗi nếu request có giá trị khác của batch. User khác nhau thì batch riêng.
- Chỉ item upload (body stream) bị dời xuống cuối request, giữ thứ tự Add; item khác giữ thứ tự Add. Server trả theo thứ tự của nó (part xong trước ghi trước, download chờ ở cổng thường ở cuối), client ghép part theo `Content-ID`. Ví dụ Add 1 upload, 2 JSON, 3 download, 4 JSON → request 2, 3, 4, 1 → response 2, 4, 1 theo thứ tự xong, rồi 3.
- Kết quả JSON đọc theo thứ tự nào cũng được; download đọc tuần tự với nhau (đọc hết, dispose hoặc `Skip()` cái đang đứng trước). Dispose download giữa chừng chỉ xả phần còn lại khi còn item chưa đọc, tối đa `MaxDrainBytes`; `Skip()` download cũng xả tối đa `MaxDrainBytes`, quá thì phần còn lại của batch bị bỏ và mọi item chưa đọc lỗi. `BatchResult` không thread-safe.

- Generator client contract (đi kèm gói): `[GenerateApiClient(typeof(IProductApi))] public partial class ProductClient : BaseApi { ctor }` → generator cài interface (`client.GetAsync(...)` gọi một lần) và sinh batch có kiểu: `var batch = client.Batch(); var g = batch.Get(1);` trả `BatchResultHandle<T>` / `BatchVoidResultHandle` / `BatchStreamHandle`. Factory request ẩn (internal); cần thêm header thì tự dựng bằng `CreateRequest()`. Method lớp đã tự viết (kể cả cài tường minh) thì không sinh. Lỗi biên dịch `TQKHTTP001`-`018`, cảnh báo `TQKHTTP019`-`020`.

Ví dụ đầy đủ ở README tiếng Anh; thiết kế ở [ContractHttpDesign-vi.md](../../Docs/designs/ContractHttpDesign-vi.md).
