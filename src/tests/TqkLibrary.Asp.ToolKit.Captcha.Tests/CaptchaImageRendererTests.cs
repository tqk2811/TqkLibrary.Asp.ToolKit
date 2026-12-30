using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Enums;
using TqkLibrary.Asp.ToolKit.Captcha.Options;

using Xunit;

namespace TqkLibrary.Asp.ToolKit.Captcha.Tests;

public sealed class CaptchaImageRendererTests
{
    [Theory]
    [InlineData(CaptchaImageStyle.Decoy)]
    [InlineData(CaptchaImageStyle.Classic)]
    public void Render_ReturnsPngOfTheConfiguredSize_DifferentEachTime(CaptchaImageStyle style)
    {
        var renderer = new CaptchaImageRenderer(new CaptchaImageOptions { Style = style, DisplayWidth = 160, DisplayHeight = 50, PixelRatio = 3 });

        var first = renderer.Render("AKCUV");

        using var bitmap = SKBitmap.Decode(first);
        Assert.Equal((480, 150), (bitmap.Width, bitmap.Height));
        Assert.Equal(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, first[..4]);
        Assert.NotEqual(first, renderer.Render("AKCUV"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)] // longer than the palette and wider than the image
    public void Render_AcceptsAnyLength(int length)
    {
        using var bitmap = SKBitmap.Decode(new CaptchaImageRenderer().Render(new string('W', length)));
        Assert.Contains(bitmap.Pixels, x => x != new CaptchaImageOptions().Background);
    }

    [Fact]
    public void DefaultStyle_IsDecoy_WithTheChosenStrengths()
    {
        var options = new CaptchaImageOptions();
        Assert.Equal((CaptchaImageStyle.Decoy, 2.4f, 0.3f), (options.Style, options.DecoyShadeGain, options.DecoyRingOpacity));
    }

    [Fact]
    public void Render_DrawsEveryDefaultCharacter_InBothCases()
    {
        var renderer = new CaptchaImageRenderer();
        Assert.NotEmpty(renderer.Render(CaptchaTextGenerator.Alphabet));
        Assert.NotEmpty(renderer.Render(CaptchaTextGenerator.Alphabet.ToLowerInvariant()));
    }

    [Fact]
    public void Render_AcceptsAPaletteWithDuplicates()
    {
        var renderer = new CaptchaImageRenderer(new() { Palette = [SKColors.Red, SKColors.Red, SKColors.Blue] });
        for (var i = 0; i < 50; i++)
            Assert.NotEmpty(renderer.Render("AC"));
    }

    [Theory]
    [InlineData("AB7")]
    [InlineData("A B")]
    public void Render_Decoy_RejectsCharactersOutsideTheFont(string text) =>
        Assert.Throws<InvalidOperationException>(() => new CaptchaImageRenderer().Render(text));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Render_RejectsEmptyText(string text) => Assert.Throws<ArgumentException>(() => new CaptchaImageRenderer().Render(text));

    [Fact]
    public void Constructor_RejectsUnusableOptions()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaImageRenderer(new() { DisplayWidth = 0 }));
        Assert.Throws<ArgumentException>(() => new CaptchaImageRenderer(new() { Palette = [] }));
        Assert.Throws<ArgumentException>(() => new CaptchaImageRenderer(new() { Style = CaptchaImageStyle.Classic, FontFamilies = [] }));
        Assert.Throws<ArgumentException>(() => new CaptchaImageRenderer(new() { Palette = [SKColors.Red, SKColors.Red] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaImageRenderer(new() { DecoyShadeGain = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaImageRenderer(new() { DecoyShadeGain = float.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaImageRenderer(new() { DecoyRingOpacity = 1.1f }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CaptchaImageRenderer(new() { Style = (CaptchaImageStyle)9 }));
    }

    [Fact]
    public async Task Render_IsThreadSafe()
    {
        var renderer = new CaptchaImageRenderer();
        var images = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => renderer.Render(CaptchaTextGenerator.Create()))));
        Assert.All(images, x => Assert.NotEmpty(x));
    }

    [Fact]
    public void DefaultPalette_IsReadable_AndHasNoDuplicates()
    {
        var options = new CaptchaImageOptions();
        Assert.All(options.Palette, color => Assert.True(Contrast(color, options.Background) >= 4.5, color.ToString()));
        Assert.Equal(options.Palette.Count, options.Palette.Distinct().Count());
    }

    [Fact]
    public void TextGenerator_UsesOnlyUnambiguousCharacters()
    {
        var text = CaptchaTextGenerator.Create(500);
        Assert.Equal(500, text.Length);
        Assert.All(text, c => Assert.Contains(c, "ACDEFGHJKLPTUXY"));
    }

    /// <summary>WCAG contrast ratio.</summary>
    private static double Contrast(SKColor a, SKColor b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(SKColor c) => 0.2126 * Linear(c.Red) + 0.7152 * Linear(c.Green) + 0.0722 * Linear(c.Blue);

    private static double Linear(byte value)
    {
        var x = value / 255.0;
        return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
    }
}
