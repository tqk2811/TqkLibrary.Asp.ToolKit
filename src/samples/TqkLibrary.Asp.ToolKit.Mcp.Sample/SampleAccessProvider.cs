using System.Security.Claims;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;
using TqkLibrary.Asp.ToolKit.Mcp.Models;

namespace TqkLibrary.Asp.ToolKit.Mcp.Sample
{
    /// <summary>Demo tokens in memory. A real app looks up the hash of the token in its own storage.</summary>
    public sealed class SampleAccessProvider : IMcpAccessProvider
    {
        private static readonly Dictionary<string, (string UserId, string[] Permissions)> Tokens = new()
        {
            ["demo-admin"] = ("admin", ["Orders.View", "Orders.Delete"]),
            ["demo-viewer"] = ("viewer", ["Orders.View"]),
        };

        public ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken cancellationToken)
        {
            if (!Tokens.TryGetValue(request.Token, out var owner))
                return ValueTask.FromResult(McpAccessResult.Deny("unknown token"));

            // A tool without [Need] is not allowed: forgetting the attribute hides the tool instead of opening it.
            var tools = request.Tools
                .Where(tool => tool.Metadata.OfType<NeedAttribute>().Any(need => owner.Permissions.Contains(need.Permission)))
                .Select(tool => tool.ProtocolTool.Name);
            return ValueTask.FromResult(McpAccessResult.Allow(tools, [new Claim(ClaimTypes.NameIdentifier, owner.UserId)]));
        }
    }
}
