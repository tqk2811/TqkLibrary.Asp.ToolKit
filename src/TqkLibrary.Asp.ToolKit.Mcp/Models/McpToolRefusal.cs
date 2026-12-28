using System.Security.Claims;
using System.Text.Json.Nodes;

namespace TqkLibrary.Asp.ToolKit.Mcp.Models
{
    /// <summary>A <c>tools/call</c> that was refused, as given to <see cref="Interfaces.IMcpAccessEvents"/>.</summary>
    public sealed class McpToolRefusal
    {
        public McpToolRefusal(ClaimsPrincipal? user, string? toolName, JsonNode? arguments, bool isRegistered)
        {
            User = user;
            ToolName = toolName;
            Arguments = arguments;
            IsRegistered = isRegistered;
        }

        /// <summary>The caller, with the claims given to <see cref="McpAccessResult.Allow"/>; not a token's user when the endpoint was mapped with <c>MapMcp</c> by mistake.</summary>
        public ClaimsPrincipal? User { get; }

        /// <summary>The name the client asked for; null when it sent none or a malformed one. Unchecked client input.</summary>
        public string? ToolName { get; }

        /// <summary>The arguments as sent, not validated against the tool; null when there are none.</summary>
        public JsonNode? Arguments { get; }

        /// <summary>
        /// True when the server has a tool of that name for this request, so the token is not allowed to use it; false when
        /// the name is unknown. Tools served by a custom handler are not known to the server and give false.
        /// </summary>
        public bool IsRegistered { get; }
    }
}
