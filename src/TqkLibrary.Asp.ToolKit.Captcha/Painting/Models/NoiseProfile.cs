namespace TqkLibrary.Asp.ToolKit.Captcha.Painting.Models;

/// <summary>Noise and distortion that suit a letter style; lengths are for an image 140 pixels high.</summary>
internal sealed record NoiseProfile(
    int CurvesPerPass,
    (float Min, float Max) CurveBelowText,
    (float Min, float Max) CurveAboveText,
    float MaxDotRadius,
    (float Min, float Max) WarpAmplitude);
