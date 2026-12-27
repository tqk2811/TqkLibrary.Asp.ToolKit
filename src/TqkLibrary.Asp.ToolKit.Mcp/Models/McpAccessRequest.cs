using ModelContextProtocol.Server;

namespace TqkLibrary.Asp.ToolKit.Mcp.Models
{
    /// <summary>What <see cref="Interfaces.IMcpAccessProvider"/> is asked about.</summary>
    public sealed class McpAccessRequest
    {
        public McpAccessRequest(string token, IReadOnlyList<McpServerTool> tools)
        {
            ArgumentException.ThrowIfNullOrEmpty(token);
            ArgumentNullException.ThrowIfNull(tools);
            Token = token;
            Tools = tools;
        }

        /// <summary>The raw value of the <c>Authorization: Bearer</c> header. It is a secret: never log it.</summary>
        public string Token { get; }

        /// <summary>
        /// The tools registered on the server; <see cref="McpServerTool.Metadata"/> holds the attributes of the tool
        /// method and its class, so the app can decide from its own attributes. Tools served by a custom list handler
        /// or added in <c>ConfigureSessionOptions</c> are not included, but their names can still be allowed.
        /// </summary>
        public IReadOnlyList<McpServerTool> Tools { get; }
    }
}
