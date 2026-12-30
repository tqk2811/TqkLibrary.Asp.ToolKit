# TqkLibrary.Asp.ToolKit.Captcha

[English](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/README.md) · **Tiếng Việt**

Tự vẽ ảnh CAPTCHA (PNG): không cần dịch vụ ngoài, không cần API key.

Mỗi chữ một màu, trộn chữ đặc và chữ rỗng chỉ có viền, chữ chạm nhau, đường nhiễu trùng màu chữ đè lên chữ, rồi méo sóng cả ảnh. Mỗi lần gọi ra một ảnh khác.

## Cài đặt

```
dotnet add package TqkLibrary.Asp.ToolKit.Captcha --prerelease
```

## Cách dùng

```csharp
builder.Services.AddSingleton(new CaptchaImageRenderer());   // thread-safe

// In the endpoint that serves the image:
var answer = CaptchaTextGenerator.Create();                  // 5 characters, no 0/O, 1/I/L, 5/S, 2/Z, 8/B
byte[] png = renderer.Render(answer);
```

```html
<img src="/captcha.png" width="200" height="70" alt="CAPTCHA" />
```

Đổi hình thức bằng `CaptchaImageOptions` (cỡ ảnh, màu nền, bảng màu chữ, font):

```csharp
new CaptchaImageRenderer(new CaptchaImageOptions
{
    DisplayWidth = 240, DisplayHeight = 80, PixelRatio = 2,
    Background = SKColors.White,
    FontFamilies = ["Arial", "Georgia"],
});
```

## Phần app phải tự làm

Package chỉ vẽ ảnh. App phải:

- giữ đáp án ở server (không để trong trang hay cookie đọc được), cho hết hạn, và mỗi đáp án chỉ kiểm **một lần**, đúng hay sai;
- trả ảnh kèm `Cache-Control: no-store`;
- đặt rate limit cho endpoint ảnh: mỗi lượt gọi đều tốn CPU.

CAPTCHA ảnh chặn được bot thông thường; OCR và model AI đời mới vẫn đọc được một phần. Luôn giữ thêm một mức rate limit chặn hẳn phía sau.

## Linux

App cài thêm `SkiaSharp.NativeAssets.Linux` (cần `libfontconfig1`) và máy phải có ít nhất một font. Không có font dùng được thì `Render` ném `InvalidOperationException` thay vì trả ảnh không có chữ.

## Phụ thuộc

Chỉ phụ thuộc `SkiaSharp`; không phụ thuộc ASP.NET Core.
