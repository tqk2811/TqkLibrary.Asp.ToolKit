# TqkLibrary.Asp.ToolKit.Captcha

**English** · [Tiếng Việt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/README-vi.md)

Self-drawn CAPTCHA images (PNG): no external service, no API key.

Every letter has its own color, noise curves in the letter colors run over them, noise dots are added and the whole image is bent. Every call gives a different image.

By default the letters are drawn with the embedded [Decoy Font](#decoy-font): what a person sees as a large soft colored letter is the answer, while the crisp thin outline over it shows an unrelated letter. The outline letter is drawn at random for every image and says nothing about the answer (now and then it is the same letter); its color is another one.

Tell the user what to read, for example: *"Type the large, blurry, colored letters; ignore the thin outlines."*

## Install

```
dotnet add package TqkLibrary.Asp.ToolKit.Captcha --prerelease
```

## Usage

```csharp
builder.Services.AddSingleton(new CaptchaImageRenderer());   // thread-safe

// In the endpoint that serves the image:
var answer = CaptchaTextGenerator.Create();                  // 5 capital letters from ACDEFGHJKLPTUXY
byte[] png = renderer.Render(answer);
```

```html
<img src="/captcha.png" width="200" height="70" alt="CAPTCHA" />
```

Change the look with `CaptchaImageOptions` (size, background, palette, style):

```csharp
new CaptchaImageRenderer(new CaptchaImageOptions
{
    DisplayWidth = 240, DisplayHeight = 80, PixelRatio = 2,
    Background = SKColors.White,
    DecoyShadeGain = 2.4f,      // how strong the real letter is (default)
    DecoyRingOpacity = 0.3f,    // how visible the fake outline is, 0 to 1 (default)
});
```

| `Style` | Letters | Characters |
|---|---|---|
| `CaptchaImageStyle.Decoy` (default) | blurred letters of the embedded font under fake outlines | A to Z (lower case is drawn as capitals) |
| `CaptchaImageStyle.Classic` | solid and outlined letters mixed, touching each other, in installed fonts (`FontFamilies`) | whatever the fonts have |

`Render` throws `InvalidOperationException` for a character the style cannot draw.

## What the app must do

The package only draws. The app has to:

- keep the answer on the server (never in the page or in a readable cookie), let it expire, and accept each answer for **one** check, right or wrong;
- draw **one** image per answer and make a new answer for every image request: several images of one answer can be compared to read it;
- send the image with `Cache-Control: no-store`;
- rate limit the image endpoint: every call costs CPU.

An image CAPTCHA stops simple bots, not a determined one. In small internal tests (December 2026, 12 to 16 images each, Claude Sonnet and Opus looking at the image as is), the models solved 8 to 12 of 12 `Classic` images. Of the `Decoy` images they solved 0 of 16 to 3 of 12 when told to read the blurry letters; after the images were blurred first, 11 of 12. So `Decoy` only raises the cost of solving: keep a hard rate limit that blocks behind it.

## Linux

Add `SkiaSharp.NativeAssets.Linux` (needs `libfontconfig1`) to the app. The `Decoy` style uses only the embedded font. The `Classic` style also needs at least one installed font; without one `Render` throws `InvalidOperationException` instead of returning an image without letters.

## Decoy Font

The package embeds the unmodified **Decoy Font** (c) 2026 Mixfont, <https://www.mixfont.com/experiments/decoy-font>, with letterforms derived from DejaVu Sans Mono.

The MIT license of this package covers its code only. The font is distributed under its own license (free to use, install and share, under the DejaVu Fonts license): [DecoyFont-LICENSE.txt](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit/blob/master/src/TqkLibrary.Asp.ToolKit.Captcha/Fonts/DecoyFont-LICENSE.txt), also in the NuGet package as `licenses/DecoyFont-LICENSE.txt` and embedded in the assembly next to the font.

## Upgrading from 1.0.0-preview.1

- The default style is now `Decoy`, which ignores `FontFamilies` and draws A to Z only: an answer with digits throws. Set `Style = CaptchaImageStyle.Classic` for the previous look.
- `CaptchaTextGenerator.Create()` returns letters only.

## Dependencies

Depends only on `SkiaSharp`; not tied to ASP.NET Core.

## Links

- Source and issues: [https://github.com/tqk2811/TqkLibrary.Asp.ToolKit](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit)
- Other packages: [package list](https://github.com/tqk2811/TqkLibrary.Asp.ToolKit#packages)
