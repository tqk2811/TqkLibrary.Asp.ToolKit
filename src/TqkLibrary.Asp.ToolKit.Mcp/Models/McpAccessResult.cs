using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Mcp.Models
{
    /// <summary>The app's answer for one token: <see cref="Deny"/> or <see cref="Allow"/>.</summary>
    public sealed class McpAccessResult
    {
        private McpAccessResult(string? error, IReadOnlySet<string> toolNames, IReadOnlyList<Claim> claims)
        {
            Error = error;
            ToolNames = toolNames;
            Claims = claims;
        }

        /// <summary>Why the token was refused; null when it was accepted.</summary>
        public string? Error { get; }

        /// <summary>Names of the tools the token may see and call (case-sensitive).</summary>
        public IReadOnlySet<string> ToolNames { get; }

        /// <summary>Claims of the caller, readable by the tools through <c>HttpContext.User</c> or a <see cref="ClaimsPrincipal"/> parameter.</summary>
        public IReadOnlyList<Claim> Claims { get; }

        /// <summary>
        /// Refuses the token: the client gets a plain 401. <paramref name="error"/> is only written to the log and given to
        /// <see cref="Interfaces.IMcpAccessEvents"/>, so a client cannot tell an unknown token from an expired or revoked one.
        /// </summary>
        public static McpAccessResult Deny(string error)
        {
            ArgumentException.ThrowIfNullOrEmpty(error);
            return new McpAccessResult(error, new HashSet<string>(StringComparer.Ordinal), []);
        }

        /// <summary>
        /// Accepts the token for <paramref name="toolNames"/> only. An empty list is valid: the client connects and sees
        /// no tool. In stateful mode a <see cref="ClaimTypes.NameIdentifier"/> claim is required: the SDK binds the session
        /// to it and answers 403 without it.
        /// </summary>
        public static McpAccessResult Allow(IEnumerable<string> toolNames, IEnumerable<Claim>? claims = null)
        {
            ArgumentNullException.ThrowIfNull(toolNames);
            return new McpAccessResult(null, new HashSet<string>(toolNames, StringComparer.Ordinal), claims?.ToArray() ?? []);
        }
    }
}
