# Backlog

Việc còn treo và đề xuất của thư viện. Mỗi mục: vấn đề, vị trí, vì sao nên làm, ngày ghi. Xử lý xong thì xoá mục trong cùng commit.

### [Thấp] DownloadFile rò HttpResponseMessage khi đọc stream lỗi và bỏ qua token

- **Vấn đề**: `ReadAsStreamAsync()` gọi không truyền `cancellationToken` và nằm ngoài khối try; nếu nó ném lỗi thì `httpResponseMessage` không được dispose.
- **Vị trí**: `src/TqkLibrary.Asp.ToolKit.Integration/DownloadFile.cs:12-23`.
- **Vì sao**: rò kết nối HTTP trong pool khi lỗi; hủy không có tác dụng ở bước này.
- **Ngày ghi**: 2026-11-30

### [Thấp] HttpClientStreamWrapper thiếu override Memory/Span, dispose hai lần, Length dễ sai

- **Vấn đề**: không override `ReadAsync(Memory<byte>, ...)`/`Read(Span<byte>)` nên `Stream` gốc chuyển qua bản mảng (thuê buffer + copy). `DisposeAsync` dispose `_stream`/`_httpResponseMessage` rồi gọi `base.DisposeAsync()`, mà bản gốc gọi lại `Dispose(true)` nên dispose lần hai. `Length` trả header `Content-Length`, có thể khác số byte thật của stream (vd nội dung đã được giải nén tự động).
- **Vị trí**: `src/TqkLibrary.Asp.ToolKit.Integration/HttpClientStreamWrapper.cs:15-26`, `src/TqkLibrary.Asp.ToolKit.Integration/HttpClientStreamWrapper.cs:36`, `src/TqkLibrary.Asp.ToolKit.Integration/HttpClientStreamWrapper.cs:40-42`.
- **Vì sao**: hiệu năng khi copy stream lớn, và hành vi dispose/Length khó đoán.
- **Ngày ghi**: 2026-11-30
