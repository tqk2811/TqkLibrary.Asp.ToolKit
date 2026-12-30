using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Fonts;
using TqkLibrary.Asp.ToolKit.Captcha.Fonts.Models;
using TqkLibrary.Asp.ToolKit.Captcha.Helpers;
using TqkLibrary.Asp.ToolKit.Captcha.Painting.Interfaces;
using TqkLibrary.Asp.ToolKit.Captcha.Painting.Models;

namespace TqkLibrary.Asp.ToolKit.Captcha.Painting;

/// <summary>
/// Big blurred letters of the <see cref="DecoyFont"/>, each under a thin outline of another letter. The outline is drawn at random here: the pairs
/// built into the font never change, so a solver could look the real letter up from them.
/// </summary>
internal sealed class DecoyTextPainter : ICaptchaTextPainter
{
    /// <summary>Advance width of the monospaced font, as a part of the font size.</summary>
    private const float Advance = .602f;
    /// <summary>Half the height of a capital letter, as a part of the font size: moves the baseline so the letter is centered.</summary>
    private const float HalfCapHeight = .365f;

    private readonly DecoyFont _font;
    private readonly float _shadeGain;
    private readonly byte _ringAlpha;
    private readonly int _width;
    private readonly int _height;
    private readonly float _unit;

    public DecoyTextPainter(DecoyFont font, float shadeGain, float ringOpacity, int width, int height)
    {
        _font = font;
        _shadeGain = shadeGain;
        _ringAlpha = (byte)MathF.Round(ringOpacity * byte.MaxValue);
        _width = width;
        _height = height;
        _unit = height / 140f;
    }

    public NoiseProfile Noise { get; } = new(2, (1.2f, 2f), (1.5f, 2.6f), 2.4f, (4f, 7f));

    public void Paint(SKCanvas canvas, string text, SKColor[] colors)
    {
        // Looked up first: a character the font does not have fails before anything is drawn.
        var letters = text.Select(_font.GetLetter).ToArray();
        // Outlines use the letter colors too, so filtering by color does not separate them from the letters.
        var ringPool = colors.Take(Math.Max(2, text.Length)).ToArray();

        var step = _width * .9f / text.Length;
        using var font = new SKFont(_font.Typeface);
        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < text.Length; i++)
        {
            font.Size = Math.Min(step / .6f, _height) * CaptchaRandom.Range(.95f, 1.08f);
            var color = colors[i % colors.Length];

            var restore = canvas.Save();
            canvas.Translate(
                _width * .05f + step * (i + .5f) + CaptchaRandom.Range(-2f, 2f) * _unit,
                _height * .5f + CaptchaRandom.Range(-6f, 6f) * _unit);
            canvas.RotateDegrees(CaptchaRandom.Range(-16f, 16f));
            canvas.Translate(-font.Size * Advance / 2, font.Size * HalfCapHeight);

            foreach (var shade in letters[i].Shades)
                Fill(shade.GlyphId, color.WithAlpha((byte)Math.Min(byte.MaxValue, shade.Alpha * _shadeGain)));

            var ringColor = CaptchaRandom.Pick(ringPool.Where(x => x != color).ToArray());
            Fill(_font.GetRingGlyphId(PickRingLetter(letters[i], text[i])), ringColor.WithAlpha(_ringAlpha));
            canvas.RestoreToCount(restore);
        }

        void Fill(ushort glyphId, SKColor color)
        {
            using var path = font.GetGlyphPath(glyphId);
            if (path is null || path.IsEmpty)
                throw new InvalidOperationException($"The Decoy font has no outline for glyph {glyphId}.");
            paint.Color = color;
            canvas.DrawPath(path, paint);
        }
    }

    /// <summary>A random letter for the outline: neither the real letter nor the one the font pairs with it.</summary>
    internal static char PickRingLetter(DecoyLetter letter, char character)
    {
        var real = char.ToUpperInvariant(character);
        var candidates = Enumerable.Range('A', 26).Select(x => (char)x).Where(x => x != real && x != letter.OriginalRingLetter).ToArray();
        return CaptchaRandom.Pick(candidates);
    }
}
