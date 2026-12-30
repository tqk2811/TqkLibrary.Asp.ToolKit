# TqkLibrary.Asp.ToolKit.Captcha

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/README-vi.md)

Self-drawn CAPTCHA images (PNG): no external service, no API key.

Every letter has its own color, solid and outlined letters are mixed, letters touch each other, noise curves in the letter colors run over them, and the whole image is bent. Every call gives a different image.

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Captcha --prerelease
```

## Usage

```csharp
builder.Services.AddSingleton(new CaptchaImageRenderer());   // thread-safe

// In the endpoint that serves the image:
var answer = CaptchaTextGenerator.Create();                  // 5 characters, no 0/O, 1/I/L, 5/S, 2/Z, 8/B
byte[] png = renderer.Render(answer);
```

```html
<img src="/captcha.png" width="200" height="70" alt="CAPTCHA" />
```

Change the look with `CaptchaImageOptions` (size, background, palette, fonts):

```csharp
new CaptchaImageRenderer(new CaptchaImageOptions
{
    DisplayWidth = 240, DisplayHeight = 80, PixelRatio = 2,
    Background = SKColors.White,
    FontFamilies = ["Arial", "Georgia"],
});
```

## What the app must do

The package only draws. The app has to:

- keep the answer on the server (never in the page or in a readable cookie), let it expire, and accept each answer for **one** check, right or wrong;
- send the image with `Cache-Control: no-store`;
- rate limit the image endpoint: every call costs CPU.

An image CAPTCHA stops simple bots; modern OCR and AI models can still read some of them. Keep a hard rate limit behind it.

## Linux

Add `SkiaSharp.NativeAssets.Linux` (needs `libfontconfig1`) to the app and install at least one font. Without a usable font `Render` throws `InvalidOperationException` instead of returning an image without letters.

## Dependencies

Depends only on `SkiaSharp`; not tied to ASP.NET Core.

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Other packages: [package list](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit#packages)
