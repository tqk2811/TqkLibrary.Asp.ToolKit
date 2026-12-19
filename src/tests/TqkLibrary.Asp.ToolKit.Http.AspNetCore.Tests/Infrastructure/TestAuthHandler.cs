using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary><c>Authorization: Bearer good</c> signs in as "alice"; anything else is anonymous.</summary>
    public sealed class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public const string SchemeName = "Test";

        public TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : base(options, logger, encoder) { }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.Authorization.ToString() != "Bearer good") return Task.FromResult(AuthenticateResult.NoResult());
            ClaimsPrincipal user = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "alice")], SchemeName));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, SchemeName)));
        }
    }
}
