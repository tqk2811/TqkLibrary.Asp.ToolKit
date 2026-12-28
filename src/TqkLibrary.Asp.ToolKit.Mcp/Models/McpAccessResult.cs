using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Mcp.Models
{
    /// <summary>The app's answer for one token: <see cref="Deny"/> or <c>Allow</c>.</summary>
    public sealed class McpAccessResult
    {
        private McpAccessResult(string? error, IReadOnlySet<string> toolNames, IReadOnlyList<Claim> claims,
            Func<CancellationToken, ValueTask<IEnumerable<string>>>? loadToolNames = null)
        {
            Error = error;
            ToolNames = toolNames;
            Claims = claims;
            LoadToolNames = loadToolNames;
        }

        /// <summary>Why the token was refused; null when it was accepted.</summary>
        public string? Error { get; }

        /// <summary>Names of the tools the token may see and call (case-sensitive); empty when they are loaded later.</summary>
        public IReadOnlySet<string> ToolNames { get; }

        /// <summary>Claims of the caller, readable by the tools through <c>HttpContext.User</c> or a <see cref="ClaimsPrincipal"/> parameter.</summary>
        public IReadOnlyList<Claim> Claims { get; }

        internal Func<CancellationToken, ValueTask<IEnumerable<string>>>? LoadToolNames { get; }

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

        /// <summary>
        /// Accepts the token now and asks for its tools only when the request reaches the endpoint, once. With
        /// <c>UseTqkMcpAccess</c> a request stopped in between, for example by the rate limiter, never pays for
        /// <paramref name="loadToolNames"/>; use this when finding the tools is expensive. It runs in the scope of the
        /// request, and an exception refuses the request with 503.
        /// </summary>
        public static McpAccessResult Allow(Func<CancellationToken, ValueTask<IEnumerable<string>>> loadToolNames, IEnumerable<Claim>? claims = null)
        {
            ArgumentNullException.ThrowIfNull(loadToolNames);
            return new McpAccessResult(null, new HashSet<string>(StringComparer.Ordinal), claims?.ToArray() ?? [], loadToolNames);
        }
    }
}
