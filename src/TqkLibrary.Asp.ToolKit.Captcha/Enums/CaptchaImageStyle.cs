namespace TqkLibrary.Asp.ToolKit.Captcha.Enums;

/// <summary>How the letters of a CAPTCHA image are drawn.</summary>
public enum CaptchaImageStyle
{
    /// <summary>
    /// The embedded Decoy Font: the real letter is a large soft colored blur, and a thin crisp outline of a different letter lies over it.
    /// Only draws A to Z (lower case is drawn as upper case).
    /// </summary>
    Decoy,

    /// <summary>Solid and outlined letters in the fonts installed on the machine.</summary>
    Classic,
}
