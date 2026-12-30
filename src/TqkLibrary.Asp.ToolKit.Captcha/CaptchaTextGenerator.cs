using System.Security.Cryptography;

namespace TqkLibrary.Asp.ToolKit.Captcha;

/// <summary>Random CAPTCHA answers from a cryptographic source.</summary>
public static class CaptchaTextGenerator
{
    /// <summary>
    /// Upper-case letters that stay apart when blurred: no M, N, W, B, S, Z, O, Q, I. Letters only, because the default image style draws A to Z.
    /// </summary>
    public const string Alphabet = "ACDEFGHJKLPRTUVXY";

    public static string Create(int length = 5) => RandomNumberGenerator.GetString(Alphabet, length);
}
