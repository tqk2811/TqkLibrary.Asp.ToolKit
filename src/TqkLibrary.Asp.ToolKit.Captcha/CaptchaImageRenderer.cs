using System.Security.Cryptography;

using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Options;

namespace TqkLibrary.Asp.ToolKit.Captcha;

/// <summary>
/// Draws CAPTCHA images: a color per letter, solid and outlined letters mixed, letters touching each other, noise curves over the letters, then the
/// whole image is bent. The noise reuses the letter colors: with other colors, filtering by color would isolate every letter.
/// <para>Thread-safe; register it as a singleton. Drawing costs CPU, so rate limit the endpoint that calls it.</para>
/// </summary>
public sealed class CaptchaImageRenderer
{
    private readonly CaptchaImageOptions _options;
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
        if (_options.Palette.Count == 0 || _options.FontFamilies.Count == 0)
            throw new ArgumentException("Palette and FontFamilies must not be empty.", nameof(options));
        _width = _options.DisplayWidth * _options.PixelRatio;
        _height = _options.DisplayHeight * _options.PixelRatio;
        _unit = _height / 140f;
    }

    /// <summary>PNG image of <paramref name="text"/>, different on every call.</summary>
    /// <exception cref="InvalidOperationException">No font on this machine can draw a character (for example a Linux container without fonts).</exception>
    public byte[] Render(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var colors = _options.Palette.ToArray();
        RandomNumberGenerator.Shuffle(colors.AsSpan());
        colors = colors[..Math.Min(text.Length, colors.Length)];

        using var bitmap = new SKBitmap(new SKImageInfo(_width, _height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(_options.Background);
            DrawCurves(canvas, colors, 3, 1.5f, 2.5f);
            DrawText(canvas, text, colors);
            DrawCurves(canvas, colors, 3, 2.5f, 4f);
            DrawDots(canvas, colors);
        }
        using var warped = Warp(bitmap);
        using var data = warped.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private void DrawText(SKCanvas canvas, string text, SKColor[] colors)
    {
        // Both styles are always present: 2 or 3 outlined letters out of 5, at random positions.
        var hollow = Enumerable.Range(0, text.Length).Select(i => i < text.Length / 2 + RandomNumberGenerator.GetInt32(2)).ToArray();
        RandomNumberGenerator.Shuffle(hollow.AsSpan());

        var glyphs = new List<SKPath>();
        try
        {
            for (var i = 0; i < text.Length; i++)
                glyphs.Add(CreateGlyph(text[i]));

            // Each letter slightly overlaps the previous one, so blank columns cannot be used to cut them apart.
            var overlaps = glyphs.Select(_ => Range(0f, 7f * _unit)).ToArray();
            var total = glyphs.Sum(g => g.TightBounds.Width) - overlaps.Skip(1).Sum();
            // A long text is shrunk to fit; the margin leaves room for the distortion.
            var fit = Math.Min(1f, _width * .88f / total);
            total *= fit;
            foreach (var glyph in glyphs)
                glyph.Transform(SKMatrix.CreateScale(fit, fit));
            var x = (_width - total) / 2 + Range(-.02f, .02f) * _width;
            for (var i = 0; i < glyphs.Count; i++)
            {
                var bounds = glyphs[i].TightBounds;
                if (i > 0)
                    x -= overlaps[i] * fit;
                glyphs[i].Transform(SKMatrix.CreateTranslation(x - bounds.Left, _height / 2f - bounds.MidY + Range(-9f, 9f) * _unit));
                x += bounds.Width;
                using var paint = new SKPaint
                {
                    IsAntialias = true,
                    Color = colors[i % colors.Length],
                    Style = hollow[i] ? SKPaintStyle.Stroke : SKPaintStyle.Fill,
                    StrokeWidth = 4f * _unit * MathF.Sqrt(fit),
                    StrokeJoin = SKStrokeJoin.Round,
                };
                canvas.DrawPath(glyphs[i], paint);
            }
        }
        finally
        {
            glyphs.ForEach(g => g.Dispose());
        }
    }

    private SKPath CreateGlyph(char character)
    {
        using var typeface = SKTypeface.FromFamilyName(_options.FontFamilies[RandomNumberGenerator.GetInt32(_options.FontFamilies.Count)], SKFontStyle.Bold);
        using var font = new SKFont(typeface, Range(78f, 94f) * _unit);
        var path = font.GetTextPath(character.ToString());
        if (path is null || path.IsEmpty)
        {
            // An empty image would be a CAPTCHA nobody can solve.
            path?.Dispose();
            throw new InvalidOperationException($"No installed font can draw '{character}'.");
        }
        path.Transform(SKMatrix.CreateRotationDegrees(Range(-20f, 20f)));
        return path;
    }

    private void DrawCurves(SKCanvas canvas, SKColor[] colors, int count, float minStroke, float maxStroke)
    {
        for (var i = 0; i < count; i++)
        {
            using var paint = new SKPaint
            {
                IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Range(minStroke, maxStroke) * _unit, Color = Pick(colors),
            };
            using var path = new SKPath();
            path.MoveTo(-5, Range(.15f, .85f) * _height);
            path.CubicTo(_width * .33f, Range(-.15f, 1.15f) * _height, _width * .66f, Range(-.15f, 1.15f) * _height, _width + 5, Range(.15f, .85f) * _height);
            canvas.DrawPath(path, paint);
        }
    }

    private void DrawDots(SKCanvas canvas, SKColor[] colors)
    {
        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 90; i++)
        {
            paint.Color = Pick(colors);
            canvas.DrawCircle(Range(0, _width), Range(0, _height), Range(1f, 2.6f) * _unit, paint);
        }
    }

    /// <summary>Bends the image along both axes with a random amplitude, wavelength and phase; bilinear sampling keeps the edges smooth.</summary>
    private SKBitmap Warp(SKBitmap source)
    {
        float ampX = Range(5f, 9f) * _unit, ampY = Range(5f, 9f) * _unit;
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

    private static SKColor Pick(SKColor[] colors) => colors[RandomNumberGenerator.GetInt32(colors.Length)];

    private static float Range(float min, float max) => min + (max - min) * RandomNumberGenerator.GetInt32(10001) / 10000f;
}
