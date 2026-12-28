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
    /// the answer attached to <see cref="HttpContext.User"/>, or ends it with 401/503. The check runs in the endpoint, or
    /// earlier in the middleware of <c>UseTqkMcpAccess</c>; the provider is asked once either way.
    /// </summary>
    internal sealed class McpAccessGate
    {
        private const string BearerPrefix = "Bearer ";
        private static readonly object CheckedKey = new();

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

        /// <summary>The middleware: checks a request that routing sent to an endpoint of <c>MapTqkMcp</c>, ignores others.</summary>
        public async Task CheckEarlyAsync(HttpContext context, RequestDelegate next)
        {
            var endpoint = context.GetEndpoint();
            if (endpoint?.Metadata.GetMetadata<McpAccessEndpointMetadata>() is not null)
            {
                if (await CheckAsync(context) is not { } access)
                    return;
                var user = context.User;
                context.Items[CheckedKey] = new CheckedAccess(endpoint, access);
                SetUser(context, access, access.ToolNames);
                try
                {
                    await next(context);
                }
                finally
                {
                    // An error page re-executed by outer middleware must not run as the token's user.
                    context.Items.Remove(CheckedKey);
                    context.User = user;
                }
                return;
            }
            await next(context);
        }

        /// <summary>The endpoint itself.</summary>
        public async Task InvokeAsync(HttpContext context, RequestDelegate next)
        {
            // Removed: the answer is good for one run of one endpoint, not for a re-execution of the pipeline.
            context.Items.Remove(CheckedKey, out var value);
            var access = value is CheckedAccess done && ReferenceEquals(done.Endpoint, context.GetEndpoint())
                ? done.Access
                : await CheckAsync(context);
            if (access is null)
                return;
            if (await LoadToolNamesAsync(context, access) is not { } toolNames)
                return;
            // Also after the early check: the app's authentication may have replaced or extended the user since.
            SetUser(context, access, toolNames);
            await next(context);
        }

        /// <summary>Null when the request was refused; the response is set then.</summary>
        private async Task<McpAccessResult?> CheckAsync(HttpContext context)
        {
            var token = ReadToken(context.Request);
            if (token is null)
            {
                await RejectAsync(context, null);
                return null;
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
                Fail(context, ex);
                return null;
            }

            if (access.Error is not null)
            {
                _logger.LogInformation("MCP token refused: {Error}", access.Error);
                await RejectAsync(context, access.Error);
                return null;
            }
            return access;
        }

        /// <summary>Null when the provider failed; the response is set then.</summary>
        private async Task<IReadOnlySet<string>?> LoadToolNamesAsync(HttpContext context, McpAccessResult access)
        {
            if (access.LoadToolNames is not { } load)
                return access.ToolNames;
            try
            {
                return new HashSet<string>(await load(context.RequestAborted), StringComparer.Ordinal);
            }
            catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
            {
                Fail(context, ex);
                return null;
            }
        }

        /// <summary>Not 401: the token may be fine, and clients drop their token on 401.</summary>
        private void Fail(HttpContext context, Exception exception)
        {
            _logger.LogError(exception, "The MCP access provider failed; the request is refused.");
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }

        /// <summary>Replaces any user set by the app's own authentication: a cookie or API session must not mix with the token.</summary>
        private static void SetUser(HttpContext context, McpAccessResult access, IReadOnlySet<string> toolNames)
            => context.User = new ClaimsPrincipal(new McpAccessIdentity(access.Claims, toolNames));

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

        private async Task RejectAsync(HttpContext context, string? error)
        {
            var response = context.Response;
            response.StatusCode = StatusCodes.Status401Unauthorized;
            response.Headers[HeaderNames.WWWAuthenticate] = "Bearer";

            var headers = response.Headers.ToArray();
            try
            {
                if (context.RequestServices.GetService<IMcpAccessEvents>() is { } events)
                    await events.OnTokenRejectedAsync(context, error, context.RequestAborted);
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
                    _logger.LogError(ex, "{Method} failed; the token stays refused.", nameof(IMcpAccessEvents.OnTokenRejectedAsync));
                if (response.HasStarted)
                    return;
                // Undo a half-made answer.
                response.StatusCode = StatusCodes.Status401Unauthorized;
                response.Headers.Clear();
                foreach (var header in headers)
                    response.Headers[header.Key] = header.Value;
            }
        }

        private sealed record CheckedAccess(Endpoint Endpoint, McpAccessResult Access);
    }
}
