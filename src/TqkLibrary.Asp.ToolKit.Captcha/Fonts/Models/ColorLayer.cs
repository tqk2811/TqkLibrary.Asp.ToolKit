namespace TqkLibrary.Asp.ToolKit.Captcha.Fonts.Models;

/// <summary>One layer of a color glyph: the outline to fill and the opacity the font gives it.</summary>
internal readonly record struct ColorLayer(ushort GlyphId, byte Alpha);
