using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using ModelContextProtocol.Server;
using System.Security.Claims;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;
using TqkLibrary.Asp.ToolKit.Mcp.Models;

namespace TqkLibrary.Asp.ToolKit.Mcp
{
    /// <summary>
    /// Runs in front of the MCP endpoint (singleton): reads the token, asks the app, then lets the request through with
    /// the answer attached to <see cref="HttpContext.User"/>, or ends it with 401/503.
    /// </summary>
    internal sealed class McpAccessGate
    {
        private const string BearerPrefix = "Bearer ";

        private readonly IOptions<McpServerOptions> _serverOptions;
        private readonly ILogger<McpAccessGate> _logger;

        public McpAccessGate(IOptions<McpServerOptions> serverOptions, ILogger<McpAccessGate> logger)
        {
            _serverOptions = serverOptions;
            _logger = logger;
        }

        /// <summary>
        /// Throws when a tool carries <c>[Authorize]</c>: the SDK then fails <c>tools/list</c> for every token (or, with
        /// its authorization filters, decides a second time next to the provider).
        /// </summary>
        public void ThrowIfToolsUseAuthorize()
        {
            var names = GetTools().Where(tool => tool.Metadata.OfType<IAuthorizeData>().Any())
                .Select(tool => tool.ProtocolTool.Name).ToArray();
            if (names.Length > 0)
                throw new InvalidOperationException(
                    $"Remove [Authorize] from these MCP tools and decide in {nameof(IMcpAccessProvider)}: {string.Join(", ", names)}.");
        }

        public async Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            var token = ReadToken(context.Request);
            if (token is null)
            {
                Reject(context);
                return;
            }

            McpAccessResult access;
            try
            {
                var provider = context.RequestServices.GetRequiredService<IMcpAccessProvider>();
                access = await provider.GetAccessAsync(new McpAccessRequest(token, GetTools()), context.RequestAborted)
                    ?? throw new InvalidOperationException($"{provider.GetType()} returned null.");
            }
            catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
            {
                // Not 401: the token may be fine, and clients drop their token on 401.
                _logger.LogError(ex, "The MCP access provider failed; the request is refused.");
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }

            if (access.Error is not null)
            {
                _logger.LogInformation("MCP token refused: {Error}", access.Error);
                Reject(context);
                return;
            }

            // Replaces any user set by the app's own authentication: a cookie or API session must not mix with the token.
            context.User = new ClaimsPrincipal(new McpAccessIdentity(access.Claims, access.ToolNames));
            await next(context);
        }

        private McpServerTool[] GetTools() => _serverOptions.Value.ToolCollection?.ToArray() ?? [];

        private static string? ReadToken(HttpRequest request)
        {
            var values = request.Headers.Authorization;
            if (values.Count != 1 || values[0] is not { } header
                || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
                return null;
            var token = header[BearerPrefix.Length..].Trim();
            return token.Length == 0 ? null : token;
        }

        private static void Reject(HttpContext context)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";
        }
    }
}
