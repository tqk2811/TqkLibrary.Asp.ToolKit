using System.Security.Cryptography;

namespace TqkLibrary.Asp.ToolKit.Captcha;

/// <summary>Random CAPTCHA answers from a cryptographic source.</summary>
public static class CaptchaTextGenerator
{
    /// <summary>Upper-case letters and digits without the easily confused ones (0/O, 1/I/L, 5/S, 2/Z, 8/B).</summary>
    public const string Alphabet = "ACDEFGHJKMNPQRTUVWXY34679";

    public static string Create(int length = 5) => RandomNumberGenerator.GetString(Alphabet, length);
}
