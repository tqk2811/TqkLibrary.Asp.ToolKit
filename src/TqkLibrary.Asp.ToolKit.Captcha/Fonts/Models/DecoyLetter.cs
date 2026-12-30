namespace TqkLibrary.Asp.ToolKit.Captcha.Fonts.Models;

/// <summary>
/// A letter of the Decoy font. <paramref name="Shades"/> stacked make the blurred real letter; <paramref name="OriginalRingLetter"/> is the letter
/// whose outline the font itself lays over it.
/// </summary>
internal sealed record DecoyLetter(ushort GlyphId, IReadOnlyList<ColorLayer> Shades, ushort RingGlyphId, char OriginalRingLetter);
