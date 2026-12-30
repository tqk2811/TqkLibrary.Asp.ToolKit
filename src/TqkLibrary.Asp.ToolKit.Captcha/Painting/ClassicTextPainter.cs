using System.Security.Cryptography;

using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Helpers;
using TqkLibrary.Asp.ToolKit.Captcha.Painting.Interfaces;
using TqkLibrary.Asp.ToolKit.Captcha.Painting.Models;

namespace TqkLibrary.Asp.ToolKit.Captcha.Painting;

/// <summary>Solid and outlined letters in installed fonts, touching each other.</summary>
internal sealed class ClassicTextPainter : ICaptchaTextPainter
{
    private readonly IReadOnlyList<string> _fontFamilies;
    private readonly int _width;
    private readonly int _height;
    private readonly float _unit;

    public ClassicTextPainter(IReadOnlyList<string> fontFamilies, int width, int height)
    {
        _fontFamilies = fontFamilies;
        _width = width;
        _height = height;
        _unit = height / 140f;
    }

    public NoiseProfile Noise { get; } = new(3, (1.5f, 2.5f), (2.5f, 4f), 2.6f, (5f, 9f));

    public void Paint(SKCanvas canvas, string text, SKColor[] colors)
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
            var overlaps = glyphs.Select(_ => CaptchaRandom.Range(0f, 7f * _unit)).ToArray();
            var total = glyphs.Sum(g => g.TightBounds.Width) - overlaps.Skip(1).Sum();
            // A long text is shrunk to fit; the margin leaves room for the distortion.
            var fit = Math.Min(1f, _width * .88f / total);
            total *= fit;
            foreach (var glyph in glyphs)
                glyph.Transform(SKMatrix.CreateScale(fit, fit));
            var x = (_width - total) / 2 + CaptchaRandom.Range(-.02f, .02f) * _width;
            for (var i = 0; i < glyphs.Count; i++)
            {
                var bounds = glyphs[i].TightBounds;
                if (i > 0)
                    x -= overlaps[i] * fit;
                glyphs[i].Transform(SKMatrix.CreateTranslation(x - bounds.Left, _height / 2f - bounds.MidY + CaptchaRandom.Range(-9f, 9f) * _unit));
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
        using var typeface = SKTypeface.FromFamilyName(CaptchaRandom.Pick(_fontFamilies), SKFontStyle.Bold);
        using var font = new SKFont(typeface, CaptchaRandom.Range(78f, 94f) * _unit);
        var path = font.GetTextPath(character.ToString());
        if (path is null || path.IsEmpty)
        {
            // An empty image would be a CAPTCHA nobody can solve.
            path?.Dispose();
            throw new InvalidOperationException($"No installed font can draw '{character}'.");
        }
        path.Transform(SKMatrix.CreateRotationDegrees(CaptchaRandom.Range(-20f, 20f)));
        return path;
    }
}
