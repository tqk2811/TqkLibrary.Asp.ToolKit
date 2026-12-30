using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Enums;

namespace TqkLibrary.Asp.ToolKit.Captcha.Options;

/// <summary>Look of the images drawn by <see cref="CaptchaImageRenderer"/>. The defaults suit a text of 4 to 6 characters.</summary>
public sealed class CaptchaImageOptions
{
    /// <summary>Width in CSS pixels: the <c>width</c> attribute of the <c>img</c> tag.</summary>
    public int DisplayWidth { get; init; } = 200;

    /// <summary>Height in CSS pixels: the <c>height</c> attribute of the <c>img</c> tag.</summary>
    public int DisplayHeight { get; init; } = 70;

    /// <summary>Real pixels per CSS pixel, so the image stays sharp on high-density screens.</summary>
    public int PixelRatio { get; init; } = 2;

    public SKColor Background { get; init; } = new(244, 244, 238);

    /// <summary>
    /// Letter colors; every letter gets its own while there are enough. Keep them clearly different and readable on <see cref="Background"/>
    /// (the defaults have a contrast ratio of at least 4.5:1).
    /// </summary>
    public IReadOnlyList<SKColor> Palette { get; init; } =
    [
        new(190, 30, 45), new(25, 85, 190), new(20, 115, 60), new(125, 45, 165), new(150, 75, 10), new(0, 105, 120), new(180, 25, 115), new(50, 55, 70),
    ];

    /// <summary>How the letters are drawn.</summary>
    public CaptchaImageStyle Style { get; init; } = CaptchaImageStyle.Decoy;

    /// <summary>
    /// <see cref="CaptchaImageStyle.Decoy"/> only: multiplies the opacity of the blurred real letter. Higher is easier to read, for people and
    /// programs alike.
    /// </summary>
    public float DecoyShadeGain { get; init; } = 2.4f;

    /// <summary><see cref="CaptchaImageStyle.Decoy"/> only: opacity (0 to 1) of the thin outline of the fake letter.</summary>
    public float DecoyRingOpacity { get; init; } = 0.3f;

    /// <summary>
    /// <see cref="CaptchaImageStyle.Classic"/> only: font families picked at random per letter. A family missing on the machine falls back to the
    /// system default font.
    /// </summary>
    public IReadOnlyList<string> FontFamilies { get; init; } = ["Arial", "Georgia", "Verdana", "Trebuchet MS"];
}
