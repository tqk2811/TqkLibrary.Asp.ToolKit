using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Fonts;
using TqkLibrary.Asp.ToolKit.Captcha.Painting;

using Xunit;

namespace TqkLibrary.Asp.ToolKit.Captcha.Tests;

public sealed class DecoyFontTests
{
    private readonly DecoyFont _font = DecoyFont.LoadEmbedded();

    [Fact]
    public void EveryDefaultCharacter_HasOutlinesForAllItsLayers()
    {
        using var font = new SKFont(_font.Typeface, 100);
        foreach (var character in CaptchaTextGenerator.Alphabet)
        {
            var letter = _font.GetLetter(character);
            Assert.Equal(11, letter.Shades.Count);
            foreach (var glyphId in letter.Shades.Select(x => x.GlyphId).Append(letter.RingGlyphId))
            {
                using var path = font.GetGlyphPath(glyphId);
                Assert.False(path is null || path.IsEmpty, $"{character}: glyph {glyphId}");
            }
        }
    }

    [Fact]
    public void RingLetters_MatchThePairsOfTheFont()
    {
        // Pairs read from the glyph names (ring.N, ...) of the font with fontTools.
        var letters = Enumerable.Range('A', 26).Select(x => _font.GetLetter((char)x)).ToArray();

        Assert.Equal("NEGQBEONLIRTHHQRDBBIJWVKTS", string.Concat(letters.Select(x => x.OriginalRingLetter)));
        Assert.All(letters, x => Assert.Equal(x.RingGlyphId, _font.GetRingGlyphId(x.OriginalRingLetter)));
    }

    [Fact]
    public void RingDrawnOverALetter_IsNeverTheLetterItselfNorTheFontsPair()
    {
        for (var character = 'A'; character <= 'Z'; character++)
        {
            var letter = _font.GetLetter(character);
            for (var i = 0; i < 500; i++)
            {
                var ring = DecoyTextPainter.PickRingLetter(letter, char.ToLowerInvariant(character));
                Assert.InRange(ring, 'A', 'Z');
                Assert.NotEqual(character, ring);
                Assert.NotEqual(letter.OriginalRingLetter, ring);
            }
        }
    }

    [Fact]
    public void GetLetter_TakesLowerCase() => Assert.Same(_font.GetLetter('K'), _font.GetLetter('k'));

    [Theory]
    [InlineData('7')]
    [InlineData(' ')]
    [InlineData('Đ')]
    public void GetLetter_RejectsCharactersOutsideTheFont(char character) => Assert.Throws<InvalidOperationException>(() => _font.GetLetter(character));

    [Fact]
    public void BrokenFontData_IsRejected() => Assert.Throws<InvalidDataException>(() => new DecoyFont(new byte[256]));

    [Fact]
    public void ColorTables_TruncatedOrOutOfRange_AreRejected()
    {
        Assert.True(_font.Typeface.TryGetTableData(Tag("COLR"), out var colr));
        Assert.True(_font.Typeface.TryGetTableData(Tag("CPAL"), out var cpal));
        Assert.Equal(78, ColorTableParser.Parse(colr, cpal).Count);

        foreach (var length in new[] { 0, 1, 13, 14, colr.Length / 2, colr.Length - 1 })
            Assert.Throws<InvalidDataException>(() => ColorTableParser.Parse(colr.AsSpan(0, length), cpal));
        foreach (var length in new[] { 0, 11, 13, cpal.Length - 1 })
            Assert.Throws<InvalidDataException>(() => ColorTableParser.Parse(colr, cpal.AsSpan(0, length)));

        var badOffset = colr.ToArray();
        badOffset.AsSpan(4, 4).Fill(0xFF); // offset of the base glyph records
        Assert.Throws<InvalidDataException>(() => ColorTableParser.Parse(badOffset, cpal));
        var badLayerCount = colr.ToArray();
        badLayerCount.AsSpan(12, 2).Clear(); // every glyph now points outside the layer list
        Assert.Throws<InvalidDataException>(() => ColorTableParser.Parse(badLayerCount, cpal));
    }

    private static uint Tag(string name) => (uint)(name[0] << 24 | name[1] << 16 | name[2] << 8 | name[3]);
}
