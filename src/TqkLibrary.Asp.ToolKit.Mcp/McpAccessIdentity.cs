using System.Security.Claims;

namespace TqkLibrary.Asp.ToolKit.Mcp
{
    /// <summary>
    /// Carries the allowed tools on the user of the request. The SDK hands that user to the request filters in every
    /// session mode, unlike <c>IHttpContextAccessor</c>, which is not usable with a per-session execution context.
    /// </summary>
    internal sealed class McpAccessIdentity : ClaimsIdentity
    {
        private const string Type = "McpToken";

        public McpAccessIdentity(IEnumerable<Claim> claims, IReadOnlySet<string> toolNames) : base(claims, Type)
        {
            ToolNames = toolNames;
        }

        private McpAccessIdentity(McpAccessIdentity other) : base(other)
        {
            ToolNames = other.ToolNames;
        }

        public IReadOnlySet<string> ToolNames { get; }

        /// <summary>Keeps the tools when the principal is cloned (for example by a claims transformation).</summary>
        public override ClaimsIdentity Clone() => new McpAccessIdentity(this);

        /// <summary>False when the request did not come through <c>MapTqkMcp</c>: nothing is allowed then.</summary>
        public static bool IsAllowed(ClaimsPrincipal? user, string? toolName)
            => toolName is not null
               && user?.Identities.OfType<McpAccessIdentity>().FirstOrDefault() is { } identity
               && identity.ToolNames.Contains(toolName);
    }
}
