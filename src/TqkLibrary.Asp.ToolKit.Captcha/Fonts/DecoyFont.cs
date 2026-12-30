using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Fonts.Models;

namespace TqkLibrary.Asp.ToolKit.Captcha.Fonts;

/// <summary>
/// The Decoy Font (see <c>DecoyFont-LICENSE.txt</c>), embedded unmodified. Every capital letter is a color glyph: an outline ("ring") of another,
/// fixed letter, then translucent layers that add up to the letter itself. Read-only once loaded, so threads can share it.
/// </summary>
internal sealed class DecoyFont
{
    private const string ResourceName = "TqkLibrary.Asp.ToolKit.Captcha.Fonts.DecoyFont.ttf";
    private const int LetterCount = 'Z' - 'A' + 1;

    private readonly DecoyLetter[] _letters = new DecoyLetter[LetterCount];
    private readonly ushort[] _ringGlyphIds = new ushort[LetterCount];

    /// <summary>Lives as long as this object; SkiaSharp frees it with the finalizer.</summary>
    public SKTypeface Typeface { get; }

    /// <exception cref="InvalidDataException">The data is not the expected color font.</exception>
    public DecoyFont(byte[] fontData)
    {
        using var data = SKData.CreateCopy(fontData);
        Typeface = SKTypeface.FromData(data) ?? throw new InvalidDataException("The Decoy font cannot be loaded.");
        if (!Typeface.TryGetTableData(Tag("COLR"), out var colr) || !Typeface.TryGetTableData(Tag("CPAL"), out var cpal))
            throw new InvalidDataException("The Decoy font has no color tables.");
        var glyphs = ColorTableParser.Parse(colr, cpal);
        if (glyphs.Values.Any(x => x.Count < 2))
            throw new InvalidDataException("A Decoy font glyph has no ring or no shade layers.");

        // The font has one ring glyph per letter, in alphabetical order (alternate glyphs included, all 26 are in use).
        var rings = glyphs.Values.Select(x => x[0].GlyphId).Distinct().Order().ToArray();
        if (rings.Length != LetterCount || rings[^1] - rings[0] != LetterCount - 1)
            throw new InvalidDataException("The ring glyphs of the Decoy font are not the expected 26 consecutive glyphs.");
        rings.CopyTo(_ringGlyphIds, 0);

        using var font = new SKFont(Typeface);
        for (var i = 0; i < LetterCount; i++)
        {
            var glyphId = font.GetGlyph('A' + i);
            if (!glyphs.TryGetValue(glyphId, out var layers))
                throw new InvalidDataException($"The Decoy font has no color glyph for '{(char)('A' + i)}'.");
            _letters[i] = new DecoyLetter(glyphId, layers.Skip(1).ToArray(), layers[0].GlyphId, (char)('A' + layers[0].GlyphId - rings[0]));
        }
    }

    public static DecoyFont LoadEmbedded()
    {
        using var stream = typeof(DecoyFont).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new DecoyFont(memory.ToArray());
    }

    /// <summary>The letter drawing <paramref name="character"/>; lower case gives the capital.</summary>
    /// <exception cref="InvalidOperationException">The font only draws A to Z.</exception>
    public DecoyLetter GetLetter(char character)
    {
        var upper = char.ToUpperInvariant(character);
        if (upper is < 'A' or > 'Z')
            throw new InvalidOperationException($"The Decoy font cannot draw '{character}': it only has the letters A to Z.");
        return _letters[upper - 'A'];
    }

    /// <summary>Glyph of the outline shaped like <paramref name="letter"/> (A to Z).</summary>
    public ushort GetRingGlyphId(char letter) => _ringGlyphIds[letter - 'A'];

    private static uint Tag(string name) => (uint)(name[0] << 24 | name[1] << 16 | name[2] << 8 | name[3]);
}
