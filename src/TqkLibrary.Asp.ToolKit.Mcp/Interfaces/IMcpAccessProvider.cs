using TqkLibrary.Asp.ToolKit.Mcp.Models;

namespace TqkLibrary.Asp.ToolKit.Mcp.Interfaces
{
    /// <summary>
    /// The one question the package asks the app: given this token, an error or the tools it may use. What a token is,
    /// where it is stored, when it expires and who may use which tool are all decided here.
    /// <para>
    /// Called once for EVERY HTTP request to the MCP endpoint, resolved from the request scope. The package caches
    /// nothing; cache inside the implementation when the lookup is expensive.
    /// </para>
    /// <para>An exception refuses the request with 503 and is logged; it never grants access.</para>
    /// </summary>
    public interface IMcpAccessProvider
    {
        ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken cancellationToken);
    }
}
