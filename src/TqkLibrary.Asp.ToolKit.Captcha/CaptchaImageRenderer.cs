using System.Security.Cryptography;

using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Enums;
using TqkLibrary.Asp.ToolKit.Captcha.Fonts;
using TqkLibrary.Asp.ToolKit.Captcha.Helpers;
using TqkLibrary.Asp.ToolKit.Captcha.Options;
using TqkLibrary.Asp.ToolKit.Captcha.Painting;
using TqkLibrary.Asp.ToolKit.Captcha.Painting.Interfaces;

namespace TqkLibrary.Asp.ToolKit.Captcha;

/// <summary>
/// Draws CAPTCHA images: a color per letter (<see cref="CaptchaImageStyle"/> picks how letters look), noise curves over the letters, dots, then the
/// whole image is bent. The noise reuses the letter colors: with other colors, filtering by color would isolate every letter.
/// <para>Thread-safe; register it as a singleton. Drawing costs CPU, so rate limit the endpoint that calls it.</para>
/// </summary>
public sealed class CaptchaImageRenderer
{
    private readonly CaptchaImageOptions _options;
    private readonly ICaptchaTextPainter _painter;
    /// <summary>Without duplicates: the painters rely on every entry being another color.</summary>
    private readonly SKColor[] _palette;
    private readonly int _width;
    private readonly int _height;
    /// <summary>Sizes below are written for an image 140 pixels high.</summary>
    private readonly float _unit;

    public CaptchaImageRenderer(CaptchaImageOptions? options = null)
    {
        _options = options ?? new CaptchaImageOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.DisplayWidth, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.DisplayHeight, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_options.PixelRatio, nameof(options));
        if (_options.Palette.Count == 0)
            throw new ArgumentException("Palette must not be empty.", nameof(options));
        _palette = _options.Palette.Distinct().ToArray();
        _width = _options.DisplayWidth * _options.PixelRatio;
        _height = _options.DisplayHeight * _options.PixelRatio;
        _unit = _height / 140f;
        _painter = _options.Style switch
        {
            CaptchaImageStyle.Decoy => CreateDecoyPainter(),
            CaptchaImageStyle.Classic when _options.FontFamilies.Count > 0 => new ClassicTextPainter(_options.FontFamilies, _width, _height),
            CaptchaImageStyle.Classic => throw new ArgumentException("FontFamilies must not be empty.", nameof(options)),
            _ => throw new ArgumentOutOfRangeException(nameof(options), _options.Style, "Unknown CAPTCHA style."),
        };
    }

    /// <summary>PNG image of <paramref name="text"/>, different on every call.</summary>
    /// <exception cref="InvalidOperationException">
    /// A character cannot be drawn: <see cref="CaptchaImageStyle.Decoy"/> only has A to Z; <see cref="CaptchaImageStyle.Classic"/> needs an installed
    /// font (a Linux container may have none).
    /// </exception>
    public byte[] Render(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var colors = _palette.ToArray();
        RandomNumberGenerator.Shuffle(colors.AsSpan());
        var noise = _painter.Noise;
        // Noise only takes colors that letters use.
        var used = colors[..Math.Min(text.Length, colors.Length)];

        using var bitmap = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(_options.Background);
            DrawCurves(canvas, used, noise.CurvesPerPass, noise.CurveBelowText);
            _painter.Paint(canvas, text, colors);
            DrawCurves(canvas, used, noise.CurvesPerPass, noise.CurveAboveText);
            DrawDots(canvas, used, noise.MaxDotRadius);
        }
        using var warped = Warp(bitmap, noise.WarpAmplitude);
        using var warpedPixels = warped.PeekPixels()!; // a bitmap just filled with pixels always has them
        // Blurred letters compress slowly: the default settings cost about three times more CPU than these, for files some 15% smaller.
        using var data = warpedPixels.Encode(new SKPngEncoderOptions(SKPngEncoderFilterFlags.Sub, 3))
            ?? throw new InvalidOperationException("The CAPTCHA image could not be encoded.");
        return data.ToArray();
    }

    private DecoyTextPainter CreateDecoyPainter()
    {
        if (_palette.Length < 2)
            throw new ArgumentException("The Decoy style needs at least two colors.", "options");
        if (!(_options.DecoyShadeGain > 0))
            throw new ArgumentOutOfRangeException("options", _options.DecoyShadeGain, "DecoyShadeGain must be positive.");
        if (!(_options.DecoyRingOpacity is >= 0 and <= 1))
            throw new ArgumentOutOfRangeException("options", _options.DecoyRingOpacity, "DecoyRingOpacity must be from 0 to 1.");
        return new DecoyTextPainter(DecoyFont.LoadEmbedded(), _options.DecoyShadeGain, _options.DecoyRingOpacity, _width, _height);
    }

    private void DrawCurves(SKCanvas canvas, SKColor[] colors, int count, (float Min, float Max) stroke)
    {
        for (var i = 0; i < count; i++)
        {
            using var paint = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Range(stroke.Min, stroke.Max) * _unit, Color = CaptchaRandom.Pick(colors),
            };
            using var path = new SKPath();
            path.MoveTo(-5, Range(.15f, .85f) * _height);
            path.CubicTo(_width * .33f, Range(-.15f, 1.15f) * _height, _width * .66f, Range(-.15f, 1.15f) * _height, _width + 5, Range(.15f, .85f) * _height);
            canvas.DrawPath(path, paint);
        }
    }

    private void DrawDots(SKCanvas canvas, SKColor[] colors, float maxRadius)
    {
        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 90; i++)
        {
            paint.Color = CaptchaRandom.Pick(colors);
            canvas.DrawCircle(Range(0, _width), Range(0, _height), Range(1f, maxRadius) * _unit, paint);
        }
    }

    /// <summary>Bends the image along both axes with a random amplitude, wavelength and phase; bilinear sampling keeps the edges smooth.</summary>
    private SKBitmap Warp(SKBitmap source, (float Min, float Max) amplitude)
    {
        float ampX = Range(amplitude.Min, amplitude.Max) * _unit, ampY = Range(amplitude.Min, amplitude.Max) * _unit;
        float freqX = MathF.Tau / (Range(90f, 150f) * _unit), freqY = MathF.Tau / (Range(130f, 220f) * _unit);
        float phaseX = Range(0, MathF.Tau), phaseY = Range(0, MathF.Tau);

        var pixels = source.Pixels;
        var output = new SKColor[pixels.Length];
        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
                output[y * _width + x] = Sample(pixels, x + ampX * MathF.Sin(freqX * y + phaseX), y + ampY * MathF.Sin(freqY * x + phaseY));
        }
        return new SKBitmap(source.Info) { Pixels = output };
    }

    private SKColor Sample(SKColor[] pixels, float x, float y)
    {
        int left = (int)MathF.Floor(x), top = (int)MathF.Floor(y);
        float fx = x - left, fy = y - top;
        SKColor a = At(left, top), b = At(left + 1, top), c = At(left, top + 1), d = At(left + 1, top + 1);
        return new SKColor(Mix(a.Red, b.Red, c.Red, d.Red), Mix(a.Green, b.Green, c.Green, d.Green), Mix(a.Blue, b.Blue, c.Blue, d.Blue));

        SKColor At(int px, int py) => px < 0 || py < 0 || px >= _width || py >= _height ? _options.Background : pixels[py * _width + px];

        byte Mix(byte p, byte q, byte r, byte s) => (byte)MathF.Round((p * (1 - fx) + q * fx) * (1 - fy) + (r * (1 - fx) + s * fx) * fy);
    }

    private static float Range(float min, float max) => CaptchaRandom.Range(min, max);
}
