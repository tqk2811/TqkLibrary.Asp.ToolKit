using Microsoft.AspNetCore.Http;
using TqkLibrary.Asp.ToolKit.Mcp.Models;

namespace TqkLibrary.Asp.ToolKit.Mcp.Interfaces
{
    /// <summary>
    /// Optional: lets the app shape the answer to a refused token and record refused tool calls. Register it with
    /// <c>WithTqkAccessEvents</c>; it is scoped, so take what it needs from the constructor. Neither method can grant
    /// access. An exception is logged and the client gets the same answer as without the events.
    /// </summary>
    public interface IMcpAccessEvents
    {
        /// <summary>
        /// Called after status 401 and <c>WWW-Authenticate: Bearer</c> are set and before the response starts: change the
        /// status, the headers or the body here. Not called when the provider fails (503).
        /// </summary>
        /// <param name="context">The refused request. Its user is not the token's: there is none.</param>
        /// <param name="error">
        /// Null when no usable bearer token was sent, else the reason given to <see cref="McpAccessResult.Deny"/>. Sending
        /// it to the client tells an unknown token from an expired one.
        /// </param>
        /// <param name="cancellationToken">Cancelled when the client disconnects.</param>
        ValueTask OnTokenRejectedAsync(HttpContext context, string? error, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;

        /// <summary>
        /// Called once per refused <c>tools/call</c>, before the "Unknown tool" error is returned; the client waits for it.
        /// </summary>
        ValueTask OnToolRefusedAsync(McpToolRefusal refusal, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
