using System.Security.Cryptography;

namespace TqkLibrary.Asp.ToolKit.Captcha.Helpers;

/// <summary>Random values from a cryptographic source, so the drawing of an image cannot be predicted.</summary>
internal static class CaptchaRandom
{
    public static float Range(float min, float max) => min + (max - min) * RandomNumberGenerator.GetInt32(10001) / 10000f;

    public static T Pick<T>(IReadOnlyList<T> items) => items[RandomNumberGenerator.GetInt32(items.Count)];
}
