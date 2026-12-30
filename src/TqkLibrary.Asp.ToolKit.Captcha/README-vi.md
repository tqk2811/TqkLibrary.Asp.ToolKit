# TqkLibrary.Asp.ToolKit.Captcha

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/README.md) · **Tiếng Việt**

Tự vẽ ảnh CAPTCHA (PNG): không cần dịch vụ ngoài, không cần API key.

Mỗi chữ một màu, đường nhiễu trùng màu chữ đè lên chữ, thêm chấm nhiễu, rồi méo sóng cả ảnh. Mỗi lần gọi ra một ảnh khác.

Mặc định chữ được vẽ bằng [Decoy Font](#decoy-font) nhúng sẵn: chữ to, mờ, có màu mà người nhìn thấy là đáp án, còn nét viền mảnh và sắc đè lên là một chữ không liên quan. Chữ của viền được chọn ngẫu nhiên cho từng ảnh nên không nói lên gì về đáp án (thỉnh thoảng trùng đúng chữ thật), và luôn khác màu chữ.

Nên ghi cho người dùng biết phải đọc gì, ví dụ: *"Nhập các chữ to, mờ, có màu; bỏ qua nét viền mảnh"*.

## Cài đặt

```
dotnet add package TqkLibrary.Asp.ToolKit.Captcha --prerelease
```

## Cách dùng

```csharp
builder.Services.AddSingleton(new CaptchaImageRenderer());   // thread-safe

// In the endpoint that serves the image:
var answer = CaptchaTextGenerator.Create();                  // 5 capital letters from ACDEFGHJKLPTUXY
byte[] png = renderer.Render(answer);
```

```html
<img src="/captcha.png" width="200" height="70" alt="CAPTCHA" />
```

Đổi hình thức bằng `CaptchaImageOptions` (cỡ ảnh, màu nền, bảng màu chữ, kiểu vẽ):

```csharp
new CaptchaImageRenderer(new CaptchaImageOptions
{
    DisplayWidth = 240, DisplayHeight = 80, PixelRatio = 2,
    Background = SKColors.White,
    DecoyShadeGain = 2.4f,      // how strong the real letter is (default)
    DecoyRingOpacity = 0.3f,    // how visible the fake outline is, 0 to 1 (default)
});
```

| `Style` | Chữ | Ký tự vẽ được |
|---|---|---|
| `CaptchaImageStyle.Decoy` (mặc định) | chữ mờ của font nhúng sẵn, bên trên là viền giả | A đến Z (chữ thường vẽ thành chữ hoa) |
| `CaptchaImageStyle.Classic` | trộn chữ đặc và chữ rỗng, chạm nhau, bằng font cài trên máy (`FontFamilies`) | tuỳ font |

`Render` ném `InvalidOperationException` khi gặp ký tự mà kiểu đang chọn không vẽ được.

## Phần app phải tự làm

Package chỉ vẽ ảnh. App phải:

- giữ đáp án ở server (không để trong trang hay cookie đọc được), cho hết hạn, và mỗi đáp án chỉ kiểm **một lần**, đúng hay sai;
- mỗi đáp án chỉ vẽ **một** ảnh, mỗi lần xin ảnh thì tạo đáp án mới: có nhiều ảnh của cùng một đáp án thì so với nhau là đọc ra;
- trả ảnh kèm `Cache-Control: no-store`;
- đặt rate limit cho endpoint ảnh: mỗi lượt gọi đều tốn CPU.

CAPTCHA ảnh chặn được bot thông thường, không chặn được bot quyết tâm. Thử nghiệm nội bộ nhỏ (12/2026, mỗi lượt 12–16 ảnh, đưa ảnh thẳng cho Claude Sonnet và Opus): ảnh `Classic` giải đúng 8–12/12. Ảnh `Decoy` thì được dặn đọc chữ mờ cũng chỉ giải đúng từ 0/16 tới 3/12, còn làm mờ ảnh trước thì 11/12. Vậy `Decoy` chỉ làm việc giải tốn công hơn: vẫn phải có một mức rate limit chặn hẳn phía sau.

## Linux

App cài thêm `SkiaSharp.NativeAssets.Linux` (cần `libfontconfig1`). Kiểu `Decoy` chỉ dùng font nhúng sẵn. Kiểu `Classic` còn cần máy có ít nhất một font; không có thì `Render` ném `InvalidOperationException` thay vì trả ảnh không có chữ.

## Decoy Font

Package nhúng nguyên bản (không sửa) **Decoy Font** (c) 2026 Mixfont, <https://www.mixfont.com/experiments/decoy-font>, nét chữ dẫn xuất từ DejaVu Sans Mono.

Giấy phép MIT của package chỉ áp dụng cho code. Font được phân phối theo giấy phép riêng (được dùng, cài và chia sẻ miễn phí, theo giấy phép DejaVu Fonts): [DecoyFont-LICENSE.txt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/Fonts/DecoyFont-LICENSE.txt), trong gói NuGet nằm ở `licenses/DecoyFont-LICENSE.txt` và được nhúng trong dll cạnh font.

## Nâng cấp từ 1.0.0-preview.1

- Kiểu mặc định nay là `Decoy`: bỏ qua `FontFamilies` và chỉ vẽ A đến Z, đáp án có chữ số sẽ ném lỗi. Muốn như cũ thì đặt `Style = CaptchaImageStyle.Classic`.
- `CaptchaTextGenerator.Create()` chỉ còn sinh chữ cái.

## Phụ thuộc

Chỉ phụ thuộc `SkiaSharp`; không phụ thuộc ASP.NET Core.
