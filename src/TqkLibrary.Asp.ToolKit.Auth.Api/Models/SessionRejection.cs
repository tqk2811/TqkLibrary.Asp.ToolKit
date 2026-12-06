namespace TqkLibrary.Asp.ToolKit.Auth.Api.Models
{
    /// <summary>
    /// Why <see cref="SessionTokenAuthenticationHandler"/> rejected the token of the current request. Stored as an
    /// <see cref="Microsoft.AspNetCore.Http.HttpContext.Features"/> entry; read it in
    /// <see cref="SessionTokenAuthenticationOptions.OnChallenge"/> (or through
    /// <see cref="Extensions.SessionRejectionHttpContextExtensions.GetSessionRejection"/>) to write a custom 401 body.
    /// </summary>
    /// <param name="Reason">Reason code (<see cref="SessionRejectionReasons"/> or the app's own), null when not given.</param>
    /// <param name="Message">Failure message of the authentication result (diagnostics, not meant for end users).</param>
    public sealed record SessionRejection(string? Reason, string Message)
    {
        /// <summary>
        /// Name of the scheme that rejected the token. With several session token schemes in one policy the feature holds
        /// the rejection of the LAST scheme that rejected.
        /// </summary>
        public string? AuthenticationScheme { get; init; }
    }
}
