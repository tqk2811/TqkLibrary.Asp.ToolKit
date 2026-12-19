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

### [Vừa] CurrentUserCache ném lỗi khi app đăng ký IMemoryCache có SizeLimit

- Vấn đề: `CurrentUserCache.Set` và `SetFailure` ghi vào `IMemoryCache` dùng chung của app mà không đặt `Size`. Khi app cấu hình `AddMemoryCache(o => o.SizeLimit = ...)`, `MemoryCache.Set` ném `InvalidOperationException` ("Cache entry must specify a value for Size when SizeLimit is set") ở mọi request đã đăng nhập, nên mọi trang có cookie đều lỗi 500. `DeviceChallengeService` đã xử lý đúng chuyện này (`Size = 1`, có comment), còn `CurrentUserCache` thì chưa.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Auth.Web/CurrentUserCache.cs:42-44`, `src/TqkLibrary.Asp.ToolKit.Auth.Web/CurrentUserCache.cs:61-63`
- Vì sao: crash toàn site chỉ vì app bật SizeLimit cho cache của nó; sửa: thêm `.SetSize(1)` cho cả hai entry (hoặc dùng `MemoryCache` riêng như `DeviceBindingCache`), kèm test với `SizeLimit`.
- Ngày ghi: 2026-11-30

### [Vừa] PostData.PostAsJsonAsync đọc toàn bộ body rồi bỏ, không truyền token, làm mất nội dung lỗi

- Vấn đề: `ReadAsStringAsync()` đọc hết body (không giới hạn kích thước, không truyền `cancellationToken`) vào biến `body` không dùng tới, sau đó `EnsureSuccessStatusCode()` ném `HttpRequestException` mà không kèm body đó.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Integration/PostData.cs:14-18`
- Vì sao: response lớn làm tốn bộ nhớ vô ích, việc hủy không có tác dụng ở bước đọc body, người gọi mất thông tin lỗi của server. Sửa: bỏ dòng đọc body, hoặc chỉ đọc khi status lỗi (truyền token) và đưa body vào exception.
- Ngày ghi: 2026-11-30

### [Vừa] HttpCacheInvalidationSender làm mất invalidation đang chờ khi app tắt

- Vấn đề: khi `stoppingToken` bị huỷ, `Task.Delay(debounce, ..., stoppingToken)` ném OCE và vòng lặp `break`; nhóm `first` vừa đọc cùng mọi phần tử còn trong channel bị bỏ, không có lượt gửi cuối (flush). Process khác giữ dữ liệu cũ tới hết TTL.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Caching/Remote/HttpCacheInvalidationSender.cs:91`, `src/TqkLibrary.Asp.ToolKit.Caching/Remote/HttpCacheInvalidationSender.cs:119`
- Vì sao: một lệnh ghi DB xong ngay trước lúc deploy/restart thì invalidation của nó không bao giờ tới process khác. Sửa: khi dừng thì gom batch còn lại rồi gửi một lần bằng token có timeout ngắn (vd `HostOptions.ShutdownTimeout`), log Warning các nhóm bị bỏ.
- Ngày ghi: 2026-11-30

### [Vừa] HttpCacheInvalidationNotifier bỏ invalidation khi channel đầy mà không log

- Vấn đề: channel `DropOldest` cùng `TryWrite` bỏ nhóm cũ nhất khi đầy (vd sender đang retry lâu vì target chết). Không có log hay counter nào báo nhóm đã bị bỏ.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Caching/Remote/HttpCacheInvalidationNotifier.cs:24`, `src/TqkLibrary.Asp.ToolKit.Caching/Remote/HttpCacheInvalidationNotifier.cs:38`
- Vì sao: mất invalidation âm thầm thì cache ở process khác sai mà không ai biết. Vì TGroup là enum, số giá trị hữu hạn nên dùng một tập "dirty" (HashSet hoặc bitmask) thay cho hàng đợi: không bao giờ phải bỏ, và tự gộp trùng.
- Ngày ghi: 2026-11-30

### [Thấp] Thiếu test cho CurrentUserCache khi IMemoryCache có SizeLimit

- Vấn đề: lỗi ở mục trên không bị test nào chặn; `DeviceChallengeService` có cùng rủi ro nhưng đã sửa, cho thấy đây là chỗ dễ tái phát.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Auth.Web/CurrentUserCache.cs:36-64`
- Vì sao: một test dựng `MemoryCache` với `SizeLimit` rồi gọi `Set`/`SetFailure` là đủ chặn hồi quy.
- Ngày ghi: 2026-11-30

### [Thấp] CookieModel.ToCookie ném lỗi với Domain rỗng và Expires mất Kind khi lưu/đọc lại

- Vấn đề: `Domain` mặc định `string.Empty`; `CookieContainer.Add(Cookie)` trong `LoadCookies` ném `CookieException` khi domain rỗng, nên một model thiếu domain làm hỏng việc nạp cả danh sách. `Expires` lấy từ `Cookie.Expires` (giờ local); sau khi serialize/deserialize, `Kind` có thể thành Unspecified/Utc và cookie bị lệch giờ hết hạn theo múi giờ máy.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Integration/Models/CookieModel.cs:9`, `src/TqkLibrary.Asp.ToolKit.Integration/Models/CookieModel.cs:23`, `src/TqkLibrary.Asp.ToolKit.Integration/Models/CookieModel.cs:30`, `src/TqkLibrary.Asp.ToolKit.Integration/IntegrationExtensions.cs:40-41`
- Vì sao: dữ liệu cookie lưu ở DB/JSON không nạp lại được hoặc hết hạn sai giờ. Sửa: lưu `Expires` dạng UTC (`ToUniversalTime()` khi lưu, `SpecifyKind(Utc)` khi đọc), bỏ qua hoặc báo rõ cookie thiếu domain.
- Ngày ghi: 2026-11-30

### [Thấp] Lỗi của ISessionAccessSource.GetAsync làm request 500 thay vì từ chối xác thực có kiểm soát

- Vấn đề: `SessionAccessCache.GetAsync` gọi `load` không bắt lỗi; handler cũng không bắt, nên DB lỗi/timeout ném thẳng ra khỏi `HandleAuthenticateAsync`, cả với endpoint `[AllowAnonymous]` có token (middleware authentication chạy trước authorization).
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Auth.Api/SessionTokenAuthenticationHandler.cs:77`, `src/TqkLibrary.Asp.ToolKit.Auth.Api/SessionAccessCache.cs:89`
- Vì sao: endpoint ẩn danh cũng sập khi store lỗi; client không phân biệt được lỗi tạm thời. Sửa: ghi tài liệu rõ hành vi này, hoặc bắt lỗi (trừ `OperationCanceledException` do `RequestAborted`), log, và trả `AuthenticateResult.Fail` kèm lý do riêng (vd `Unavailable`).
- Ngày ghi: 2026-11-30

### [Thấp] KeyedStaleWhileRefreshCache: hở giữa miss cache và Promote nên load trùng rồi ghi đè slot vừa nạp

- Vấn đề: caller A miss `_cache.TryGetValue` đúng lúc caller B đang `Promote` (đã `Set` vào cache và gỡ khỏi `_pending`). Khi đó A `GetOrAdd` ra slot MỚI, load lại lần nữa, rồi `Promote` của A `Set` đè slot của B (slot này đã có giá trị).
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Caching/KeyedStaleWhileRefreshCache.cs:150`, `src/TqkLibrary.Asp.ToolKit.Caching/KeyedStaleWhileRefreshCache.cs:170`
- Vì sao: tốn một lần load thừa mỗi khi race xảy ra (stampede nhỏ, chỉ quanh lúc key mới vào). Sửa: trong `GetNewAsync`, sau `GetOrAdd` kiểm lại `_cache.TryGetValue` và dùng slot đã có nếu tìm thấy; hoặc dùng `AddOrGet` thay `Set` khi Promote.
- Ngày ghi: 2026-11-30

### [Thấp] DispatchQueue không có chế độ tắt êm (drain): việc đang chờ luôn bị huỷ

- Vấn đề: `DisposeAsync` huỷ toàn bộ việc đang chờ và báo huỷ cho việc đang chạy. Không có tuỳ chọn "ngừng nhận việc mới, chạy hết hàng đợi trong X giây". Hành vi này đúng như doc comment, nhưng với việc không chạy lại được (gửi mail, gọi API trả phí) thì việc bị mất khi deploy.
- Vị trí: `src/TqkLibrary.Asp.ToolKit.Queue/DispatchQueue.cs:105`, `src/TqkLibrary.Asp.ToolKit.Queue/DispatchQueue.cs:171`
- Vì sao: người dùng thư viện dễ nghĩ app tắt êm thì việc đã submit vẫn chạy. Gợi ý: thêm `DrainAsync(TimeSpan timeout)` hoặc `ShutdownMode`, và ghi rõ trong README là caller phải tự lưu việc bền (outbox) nếu cần.
- Ngày ghi: 2026-11-30

### [Vừa] Analyzer kiểm controller khớp interface contract

- Vấn đề: controller cài interface contract (`TqkLibrary.Asp.ToolKit.Contracts`) nhưng vẫn có thể tự gắn route/binding ASP lệch với attribute `Api*` của interface; convention của `Http.AspNetCore` chỉ chép được khi controller không tự khai.
- Vị trí: thiết kế ở `Docs/designs/ContractHttpDesign-vi.md` (mục "Luật contract và giới hạn").
- Vì sao: lệch route/binding chỉ lộ khi gọi thật; analyzer báo lỗi lúc biên dịch.
- Ngày ghi: 2026-12-19

### [Thấp] Contract: metadata cho file/stream (tên file, Content-Type, multipart/form-data)

- Vấn đề: contract đã nhận `Task<Stream>` và body `Stream` (cả trong batch), nhưng chưa có quy ước khai tên file, Content-Type của download, hay upload kiểu `multipart/form-data` nhiều file kèm trường.
- Vị trí: `Docs/designs/ContractHttpDesign-vi.md` (mục "Tóm tắt quyết định").
- Vì sao: tải file là nhu cầu thường gặp; hiện phải viết tay bằng `RequestBuilder`.
- Ngày ghi: 2026-12-19

### [Thấp] Batch item phụ thuộc item trước (dependsOn)

- Vấn đề: item batch không tham chiếu được kết quả item trước (vd tạo đơn rồi thêm dòng với id vừa tạo). Hiện item độc lập, server chạy song song (user chốt 2026-12-19), nên muốn có thì phải thêm cú pháp phụ thuộc và cho item phụ thuộc chờ item gốc.
- Vị trí: `Docs/designs/ContractHttpDesign-vi.md` (mục "Hành vi server").
- Vì sao: giảm round-trip cho luồng nhiều bước; cần cú pháp tham chiếu và luật bỏ qua khi item gốc lỗi.
- Ngày ghi: 2026-12-19
