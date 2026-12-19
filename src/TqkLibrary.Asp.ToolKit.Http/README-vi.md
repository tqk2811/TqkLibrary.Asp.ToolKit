# TqkLibrary.Asp.ToolKit.Http

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Http/README.md) · **Tiếng Việt**

Client HTTP cho envelope của `TqkLibrary.Asp.ToolKit.ViewModels`, thay cho gói ngoài `TqkLibrary.Http`.

- `BaseApi` + `RequestBuilder` + `UrlBuilder` (API fluent như `TqkLibrary.Http`); `CreateRequest()` public để code ngoài client tạo request.
- `ExecuteApiAsync<T>` / `ExecuteApiResponseAsync<T>` / `ExecuteApiVoidAsync` trong `Extensions.RequestBuilderApiExtensions`.
- `ApiException` có `ApiError` và `RequestId` khi body lỗi là `ApiErrorResponse`.
- Batch: `api.Batch()` → `Add(request)` → `.As<T>()` / `.AsResponse<T>()` / `.AsVoid()` → `SendAsync()` → `GetResult()`.
  Lỗi cấp batch ném ở `SendAsync`, lỗi từng item ném ở `GetResult`. Chỉ batch được request JSON; stream/file báo lỗi.

Ví dụ đầy đủ ở README tiếng Anh; thiết kế ở [ContractHttpDesign-vi.md](../../Docs/designs/ContractHttpDesign-vi.md).
