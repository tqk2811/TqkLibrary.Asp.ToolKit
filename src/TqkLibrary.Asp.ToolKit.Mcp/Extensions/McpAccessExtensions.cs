using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using System.Diagnostics.CodeAnalysis;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;

namespace TqkLibrary.Asp.ToolKit.Mcp.Extensions
{
    public static class McpAccessExtensions
    {
        /// <summary>
        /// Registers <typeparamref name="TProvider"/> (scoped) as the app's answer to "which tools may this token use".
        /// From then on no tool is listed or callable except through <see cref="MapTqkMcp"/>.
        /// </summary>
        public static IMcpServerBuilder WithTqkAccess<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TProvider>(
            this IMcpServerBuilder builder)
            where TProvider : class, IMcpAccessProvider
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Replace(ServiceDescriptor.Scoped<IMcpAccessProvider, TProvider>());
            builder.Services.TryAddSingleton<McpAccessGate>();
            builder.Services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IPostConfigureOptions<McpServerOptions>, McpToolAccessFilterSetup>());
            return builder;
        }

        /// <summary>
        /// Registers <typeparamref name="TEvents"/> (scoped) to shape the answer to a refused token and to record refused
        /// tool calls. Optional, and without effect unless <see cref="WithTqkAccess"/> is called too.
        /// </summary>
        public static IMcpServerBuilder WithTqkAccessEvents<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEvents>(
            this IMcpServerBuilder builder)
            where TEvents : class, IMcpAccessEvents
        {
            ArgumentNullException.ThrowIfNull(builder);
            builder.Services.Replace(ServiceDescriptor.Scoped<IMcpAccessEvents, TEvents>());
            return builder;
        }

        /// <summary>
        /// Optional: runs the token check of <see cref="MapTqkMcp"/> here instead of in the endpoint, so that the middleware
        /// after it sees the token's claims on <see cref="Microsoft.AspNetCore.Http.HttpContext.User"/>. Place it after
        /// <c>UseRouting</c> and before <c>UseRateLimiter</c>; before <c>UseRouting</c> it does nothing. A refused request
        /// ends here and never reaches that middleware. Other endpoints pass untouched.
        /// </summary>
        public static IApplicationBuilder UseTqkMcpAccess(this IApplicationBuilder app)
        {
            ArgumentNullException.ThrowIfNull(app);
            var gate = GetGate(app.ApplicationServices, nameof(UseTqkMcpAccess));
            return app.Use(next => context => gate.CheckEarlyAsync(context, next));
        }

        /// <summary>
        /// Maps the MCP endpoint behind the token check; use it instead of <c>MapMcp</c>. The app's own authentication
        /// fallback policy do not apply to it, and an MCP token opens nothing but this endpoint. Throws when a tool
        /// carries <c>[Authorize]</c>; adding <c>RequireAuthorization</c> to the endpoint is an error too.
        /// </summary>
        public static IEndpointConventionBuilder MapTqkMcp(this IEndpointRouteBuilder endpoints,
            [StringSyntax("Route")] string pattern = "/mcp")
        {
            ArgumentNullException.ThrowIfNull(endpoints);
            var gate = GetGate(endpoints.ServiceProvider, nameof(MapTqkMcp));

            gate.ThrowIfToolsUseAuthorize();

            var mcp = endpoints.MapMcp(pattern);
            mcp.Add(endpoint =>
            {
                var next = endpoint.RequestDelegate
                    ?? throw new InvalidOperationException($"MCP endpoint '{endpoint.DisplayName}' has no request delegate to protect.");
                endpoint.RequestDelegate = context => gate.InvokeAsync(context, next);
            });
            mcp.Finally(endpoint =>
            {
                // AllowAnonymous below would silently switch such a policy off.
                if (endpoint.Metadata.Any(item => item is IAuthorizeData or AuthorizationPolicy))
                    throw new InvalidOperationException(
                        $"RequireAuthorization is not supported on {nameof(MapTqkMcp)}; decide in {nameof(IMcpAccessProvider)}.");
                // The gate authenticates; a fallback policy of the app would reject every MCP request before it.
                endpoint.Metadata.Add(new AllowAnonymousAttribute());
                endpoint.Metadata.Add(new McpAccessEndpointMetadata());
            });
            return mcp;
        }

        private static McpAccessGate GetGate(IServiceProvider services, string caller)
            => services.GetService<McpAccessGate>()
                ?? throw new InvalidOperationException(
                    $"Call AddMcpServer().{nameof(WithTqkAccess)}<TProvider>() before {caller}.");
    }
}
