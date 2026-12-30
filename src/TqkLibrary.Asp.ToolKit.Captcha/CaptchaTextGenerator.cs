using System.Security.Cryptography;

namespace TqkLibrary.Asp.ToolKit.Captcha;

/// <summary>Random CAPTCHA answers from a cryptographic source.</summary>
public static class CaptchaTextGenerator
{
    /// <summary>
    /// Upper-case letters without the ones most easily mixed up when blurred (M, N, W, B, S, Z, O, Q, I, R, V). Letters only, because the default
    /// image style draws A to Z.
    /// </summary>
    public static readonly string Alphabet = "ACDEFGHJKLPTUXY";

    public static string Create(int length = 5) => RandomNumberGenerator.GetString(Alphabet, length);
}
