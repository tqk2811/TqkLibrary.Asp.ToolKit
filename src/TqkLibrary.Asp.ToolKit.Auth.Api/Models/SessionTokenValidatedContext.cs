using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Auth.Api.Models
{
    /// <summary>
    /// Argument of <see cref="SessionTokenAuthenticationOptions.OnValidated"/>: the token was accepted and
    /// <see cref="Identity"/> holds the claims built from <see cref="Session"/>. Add scheme-specific claims (for example
    /// an <c>Admin</c> role) to <see cref="Identity"/>. Runs on EVERY authenticated request: do no I/O that the cache
    /// is meant to spare.
    /// </summary>
    public sealed class SessionTokenValidatedContext
    {
        internal SessionTokenValidatedContext(HttpContext httpContext, AuthenticationScheme scheme, ClaimsIdentity identity, SessionAccessRecord session)
        {
            HttpContext = httpContext;
            Scheme = scheme;
            Identity = identity;
            Session = session;
        }

        /// <summary>The request being authenticated.</summary>
        public HttpContext HttpContext { get; }

        /// <summary>The scheme that accepted the token.</summary>
        public AuthenticationScheme Scheme { get; }

        /// <summary>The identity of the ticket (authentication type = scheme name); add claims here.</summary>
        public ClaimsIdentity Identity { get; }

        /// <summary>The (possibly cached) session record the identity was built from. Do not modify.</summary>
        public SessionAccessRecord Session { get; }
    }
}
