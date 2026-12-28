using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Text.Json;
using System.Text.Json.Nodes;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;
using TqkLibrary.Asp.ToolKit.Mcp.Models;

namespace TqkLibrary.Asp.ToolKit.Mcp
{
    /// <summary>
    /// Applies the access to <c>tools/list</c> and <c>tools/call</c>. It runs after the filters added through the
    /// builder (<c>WithRequestFilters</c>, <c>WithMessageFilters</c>) are known and goes in front of them, whatever the
    /// registration order. Only an app that inserts filters in its own later <c>PostConfigure</c> can get outside it.
    /// </summary>
    internal sealed class McpToolAccessFilterSetup : IPostConfigureOptions<McpServerOptions>
    {
        private readonly ILogger<McpToolAccessFilterSetup> _logger;

        public McpToolAccessFilterSetup(ILogger<McpToolAccessFilterSetup> logger)
        {
            _logger = logger;
        }

        public void PostConfigure(string? name, McpServerOptions options)
        {
            options.Filters.Request.ListToolsFilters.Insert(0, FilterList);
            // Calls are checked twice. The message filter comes before every tool pipeline, including the alternate-result
            // one that creates tasks; the request filter checks the name actually run, should a filter in between change it.
            options.Filters.Message.IncomingFilters.Insert(0, CheckCallMessage);
            options.Filters.Request.CallToolFilters.Insert(0, CheckCall);
        }

        private McpRequestHandler<ListToolsRequestParams, ListToolsResult> FilterList(
            McpRequestHandler<ListToolsRequestParams, ListToolsResult> next)
            => async (request, cancellationToken) =>
            {
                var result = await next(request, cancellationToken);
                // A new result: a custom handler may return one shared instance to every caller.
                return new ListToolsResult
                {
                    Tools = result.Tools.Where(tool => McpAccessIdentity.IsAllowed(request.User, tool.Name)).ToList(),
                    NextCursor = result.NextCursor,
                    Meta = result.Meta,
                    ResultType = result.ResultType,
                    TimeToLive = result.TimeToLive,
                    // The list belongs to this token; clients and proxies treat a missing scope as public.
                    CacheScope = CacheScope.Private,
                };
            };

        private McpMessageHandler CheckCallMessage(McpMessageHandler next)
            => async (context, cancellationToken) =>
            {
                if (context.JsonRpcMessage is JsonRpcRequest { Method: RequestMethods.ToolsCall } request)
                {
                    var (toolName, arguments) = ReadCall(request);
                    if (!McpAccessIdentity.IsAllowed(context.User, toolName))
                        throw await RefuseAsync(context, toolName, () => arguments, cancellationToken);
                }
                await next(context, cancellationToken);
            };

        private McpRequestHandler<CallToolRequestParams, CallToolResult> CheckCall(
            McpRequestHandler<CallToolRequestParams, CallToolResult> next)
            => async (request, cancellationToken) =>
            {
                if (!McpAccessIdentity.IsAllowed(request.User, request.Params?.Name))
                    throw await RefuseAsync(request, request.Params?.Name,
                        () => request.Params?.Arguments is { } arguments ? JsonSerializer.SerializeToNode(arguments) : null,
                        cancellationToken);
                return await next(request, cancellationToken);
            };

        private static (string? ToolName, JsonNode? Arguments) ReadCall(JsonRpcRequest request)
        {
            try
            {
                return request.Params is JsonObject parameters
                    ? (parameters["name"] is JsonValue value && value.TryGetValue(out string? name) ? name : null, parameters["arguments"])
                    : default;
            }
            catch (ArgumentException)
            {
                // A duplicate key: no name, so the call is refused and reported like any other.
                return default;
            }
        }

        /// <summary>The name is client input: cut it and drop control characters, so that it cannot flood or forge log lines.</summary>
        private static string? ForLog(string? toolName)
            => toolName is null ? null : string.Concat(toolName.Take(128).Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? '?' : c));

        /// <summary>Tells the events, then gives the error for the client; the same one whatever the events do.</summary>
        private async Task<McpProtocolException> RefuseAsync(MessageContext context, string? toolName, Func<JsonNode?> readArguments,
            CancellationToken cancellationToken)
        {
            _logger.LogInformation("MCP tool call refused: {Tool} is not allowed for this token.", ForLog(toolName));
            try
            {
                // Always an own scope: the services seen here are the request's or the root ones, depending on the session mode.
                await using var scope = context.Services?.CreateAsyncScope();
                if (scope?.ServiceProvider.GetService<IMcpAccessEvents>() is { } events)
                {
                    var isRegistered = toolName is not null
                        && context.Server.ServerOptions.ToolCollection?.TryGetPrimitive(toolName, out _) == true;
                    await events.OnToolRefusedAsync(
                        new McpToolRefusal(context.User, toolName, readArguments(), isRegistered), cancellationToken);
                }
            }
            catch (Exception ex)
            {
                if (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                    _logger.LogError(ex, "{Method} failed; the call stays refused.", nameof(IMcpAccessEvents.OnToolRefusedAsync));
            }
            // Same error as the SDK gives for a tool that does not exist, so a hidden tool is not revealed.
            return new McpProtocolException($"Unknown tool: '{toolName}'", McpErrorCode.InvalidParams);
        }
    }
}
