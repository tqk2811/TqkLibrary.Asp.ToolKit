using SkiaSharp;

using TqkLibrary.Asp.ToolKit.Captcha.Painting.Models;

namespace TqkLibrary.Asp.ToolKit.Captcha.Painting.Interfaces;

/// <summary>Draws the letters of one CAPTCHA style. Implementations are thread-safe.</summary>
internal interface ICaptchaTextPainter
{
    NoiseProfile Noise { get; }

    /// <remarks><paramref name="colors"/> is the shuffled palette: letter <c>i</c> of <paramref name="text"/> takes <c>colors[i % colors.Length]</c>.</remarks>
    void Paint(SKCanvas canvas, string text, SKColor[] colors);
}
