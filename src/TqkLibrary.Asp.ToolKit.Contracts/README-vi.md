# TqkLibrary.Asp.ToolKit.Contracts

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Contracts/README.md) · **Tiếng Việt**

Interface contract HTTP dùng chung giữa controller ASP.NET Core và bên gọi. Không phụ thuộc ASP.NET Core.

## Cách dùng

Khai báo interface với `[ApiRoute]`, `[ApiGet]`/`[ApiPost]`/`[ApiPut]`/`[ApiPatch]`/`[ApiDelete]`, ví dụ như README
tiếng Anh.

Luật:

- Method trả `Task` hoặc `Task<T>`; tham số `CancellationToken` không được gửi đi.
- Binding mặc định: tên có trong route template → route; kiểu phức tạp ở POST/PUT/PATCH → body; còn lại → query.
  Đổi bằng `[ApiFromRoute]`, `[ApiFromQuery]`, `[ApiFromBody]`, `[ApiFromHeader(name?)]`. Tối đa một body, GET không có body.
- Template của method bắt đầu bằng `/` thì bỏ prefix của `[ApiRoute]`.
- Kết quả `Task<Stream>` (`ApiOperation.IsStreamResult`) và tham số body kiểu `Stream` (`HasStreamBody`, mặc định là body ở POST/PUT/PATCH) là item stream: trong batch bị dời xuống cuối và đọc tuần tự.

`ApiContractReader.Default.GetOperations(typeof(IProductApi))` trả các operation đã kiểm, ném `ApiContractException`
khi vi phạm luật. Thiết kế: [ContractHttpDesign-vi.md](../../Docs/designs/ContractHttpDesign-vi.md).
