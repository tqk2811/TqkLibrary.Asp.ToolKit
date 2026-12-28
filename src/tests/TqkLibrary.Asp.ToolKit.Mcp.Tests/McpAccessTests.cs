using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using TqkLibrary.Asp.ToolKit.Mcp.Extensions;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;
using TqkLibrary.Asp.ToolKit.Mcp.Models;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Mcp.Tests
{
    public sealed class McpAccessTests
    {
        private static readonly string[] AllTools = ["read", "write", "whoami", "dynamic"];

        [Theory]
        [InlineData("admin", "read,write,whoami,dynamic")]
        [InlineData("reader", "read,whoami")]
        [InlineData("dynamic-only", "dynamic")]
        [InlineData("nothing", "")]
        public async Task List_and_call_give_the_same_answer(string token, string expected)
        {
            await using var app = await StartAsync();
            await using var client = await ConnectAsync(app, token);
            var allowed = expected.Split(',', StringSplitOptions.RemoveEmptyEntries).Order().ToArray();

            Assert.Equal(allowed, (await client.ListToolsAsync()).Select(t => t.Name).Order());
            foreach (var tool in AllTools)
            {
                if (allowed.Contains(tool))
                    Assert.NotEqual(true, (await client.CallToolAsync(tool)).IsError);
                else
                    await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync(tool));
            }
        }

        [Fact]
        public async Task Shared_dynamic_list_is_not_changed_by_filtering()
        {
            await using var app = await StartAsync();
            await using var reader = await ConnectAsync(app, "nothing");
            await using var admin = await ConnectAsync(app, "admin");
            Assert.Empty(await reader.ListToolsAsync());
            Assert.Contains(await admin.ListToolsAsync(), t => t.Name == "dynamic");
        }

        [Fact]
        public async Task List_is_marked_private_to_the_token()
        {
            await using var app = await StartAsync();
            await using var client = await ConnectAsync(app, "reader");
            Assert.Equal(CacheScope.Private, (await client.ListToolsAsync(new ListToolsRequestParams())).CacheScope);
        }

        [Fact]
        public async Task Forbidden_tool_and_missing_tool_give_the_same_error()
        {
            await using var app = await StartAsync();
            await using var client = await ConnectAsync(app, "ghost-reader");
            // "ghost" passes the access check, so its error comes from the server itself; "write" is refused by the check.
            var missing = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("ghost"));
            var forbidden = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Equal(missing.ErrorCode, forbidden.ErrorCode);
            Assert.Equal(missing.Message.Replace("ghost", "write"), forbidden.Message);
        }

        [Fact]
        public async Task Tool_sees_the_claims_of_the_token_only()
        {
            await using var app = await StartAsync();
            await using var client = await ConnectAsync(app, "reader");
            var result = await client.CallToolAsync("whoami");
            Assert.Equal("reader", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        }

        [Fact]
        public async Task Provider_is_asked_on_every_request_and_a_change_applies_at_once()
        {
            await using var app = await StartAsync();
            var state = app.Services.GetRequiredService<ProviderState>();
            await using var client = await ConnectAsync(app, "reader");
            var before = state.Calls;
            await client.CallToolAsync("read");
            await client.CallToolAsync("read");
            Assert.Equal(before + 2, state.Calls);

            state.Revoked = true;
            await Assert.ThrowsAnyAsync<Exception>(async () => await client.CallToolAsync("read"));
        }

        [Theory]
        [InlineData(null, HttpStatusCode.Unauthorized, 0)]
        [InlineData("Basic reader", HttpStatusCode.Unauthorized, 0)]
        [InlineData("Bearer ", HttpStatusCode.Unauthorized, 0)]
        [InlineData("Bearer unknown", HttpStatusCode.Unauthorized, 1)]
        [InlineData("Bearer throws", HttpStatusCode.ServiceUnavailable, 1)]
        [InlineData("Bearer null", HttpStatusCode.ServiceUnavailable, 1)]
        [InlineData("bearer reader", HttpStatusCode.OK, 1)]
        public async Task Status_of_the_endpoint(string? authorization, HttpStatusCode expected, int providerCalls)
        {
            await using var app = await StartAsync();
            using var response = await PostListAsync(app, authorization);
            Assert.Equal(expected, response.StatusCode);
            Assert.Equal(expected == HttpStatusCode.Unauthorized, response.Headers.WwwAuthenticate.Count == 1);
            if (expected != HttpStatusCode.OK)
                Assert.Empty(await response.Content.ReadAsStringAsync());
            Assert.Equal(providerCalls, app.Services.GetRequiredService<ProviderState>().Calls);
        }

        [Fact]
        public async Task App_fallback_policy_does_not_block_the_endpoint_and_the_token_opens_nothing_else()
        {
            await using var app = await StartAsync(fallbackPolicy: true);
            using var mcp = await PostListAsync(app, "Bearer reader");
            Assert.Equal(HttpStatusCode.OK, mcp.StatusCode);

            using var http = app.GetTestClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "admin");
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api")).StatusCode);
        }

        [Fact]
        public async Task Plain_MapMcp_lists_and_calls_nothing()
        {
            await using var app = await StartAsync(plainMap: true);
            await using var client = await ConnectAsync(app, "admin");
            Assert.Empty(await client.ListToolsAsync());
            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("read"));
        }

        [Fact]
        public async Task Works_in_stateful_mode()
        {
            await using var app = await StartAsync(stateful: true);
            await using var client = await ConnectAsync(app, "reader");
            Assert.Equal(["read", "whoami"], (await client.ListToolsAsync()).Select(t => t.Name).Order());
            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
        }

        [Fact]
        public void Tool_with_Authorize_fails_at_startup()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddMcpServer().WithHttpTransport().WithTools<AuthorizeTools>().WithTqkAccess<TestProvider>();
            using var app = builder.Build();
            Assert.Contains("secured", Assert.Throws<InvalidOperationException>(() => app.MapTqkMcp()).Message);
        }

        [Fact]
        public void RequireAuthorization_on_the_endpoint_is_an_error()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddMcpServer().WithHttpTransport().WithTqkAccess<TestProvider>();
            using var app = builder.Build();
            app.MapTqkMcp().RequireAuthorization();
            Assert.Throws<InvalidOperationException>(() => ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).ToList());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task App_filters_never_see_a_refused_call_and_cannot_add_to_the_list(bool accessFirst)
        {
            var seen = new ConcurrentQueue<string>();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<ProviderState>();
            var mcp = builder.Services.AddMcpServer().WithHttpTransport().WithTools<TestTools>();
            if (accessFirst)
                mcp.WithTqkAccess<TestProvider>();
            mcp.WithRequestFilters(filters =>
            {
                filters.AddListToolsFilter(next => async (request, ct) =>
                {
                    var result = await next(request, ct);
                    result.Tools.Add(new Tool { Name = "added" });
                    return result;
                });
                filters.AddCallToolFilter(next => (request, ct) =>
                {
                    seen.Enqueue("call:" + request.Params?.Name);
                    return next(request, ct);
                });
            });
#pragma warning disable MCPEXP002 // experimental: this pipeline runs outside the ordinary call filters
            builder.Services.Configure<McpServerOptions>(o => o.Filters.Request.CallToolWithAlternateFilters.Add((request, next, ct) =>
            {
                seen.Enqueue("alternate:" + request.Params?.Name);
                return next(request, ct);
            }));
#pragma warning restore MCPEXP002
            if (!accessFirst)
                mcp.WithTqkAccess<TestProvider>();
            await using var app = builder.Build();
            app.MapTqkMcp("/mcp");
            await app.StartAsync();
            await using var client = await ConnectAsync(app, "reader");

            Assert.Equal(["read", "whoami"], (await client.ListToolsAsync()).Select(t => t.Name).Order());
            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Empty(seen);
            await client.CallToolAsync("read");
            Assert.Equal(["alternate:read", "call:read"], seen);
        }

        [Fact]
        public void MapTqkMcp_without_provider_fails_at_startup()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddMcpServer().WithHttpTransport();
            using var app = builder.Build();
            Assert.Throws<InvalidOperationException>(() => app.MapTqkMcp());
        }

        private static async Task<WebApplication> StartAsync(bool fallbackPolicy = false, bool plainMap = false, bool stateful = false)
        {
            var sharedList = new ListToolsResult { Tools = [new Tool { Name = "dynamic" }] };
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddSingleton<ProviderState>();
            // Access is registered FIRST: the check must stay outermost whatever the order.
            builder.Services.AddMcpServer()
                .WithTqkAccess<TestProvider>()
                .WithHttpTransport(o => o.Stateless = !stateful)
                .WithTools<TestTools>()
                .WithListToolsHandler((_, _) => ValueTask.FromResult(sharedList))
                .WithCallToolHandler((request, _) => request.Params?.Name == "dynamic"
                    ? ValueTask.FromResult(new CallToolResult { Content = [new TextContentBlock { Text = "ok" }] })
                    : throw new McpProtocolException($"Unknown tool: '{request.Params?.Name}'", McpErrorCode.InvalidParams));
            if (fallbackPolicy)
            {
                builder.Services.AddAuthentication("Cookies").AddCookie("Cookies",
                    o => o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; });
                builder.Services.AddAuthorization(o =>
                    o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
            }
            var app = builder.Build();
            if (plainMap)
                app.MapMcp("/mcp");
            else
                app.MapTqkMcp("/mcp");
            app.MapGet("/api", () => "api");
            await app.StartAsync();
            return app;
        }

        internal static async Task<McpClient> ConnectAsync(WebApplication app, string token)
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri("http://localhost/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
            }, app.GetTestClient(), ownsHttpClient: true);
            return await McpClient.CreateAsync(transport);
        }

        internal static async Task<HttpResponseMessage> PostListAsync(WebApplication app, string? authorization, CancellationToken cancellationToken = default)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
            };
            request.Headers.Accept.ParseAdd("application/json");
            request.Headers.Accept.ParseAdd("text/event-stream");
            if (authorization is not null)
                request.Headers.TryAddWithoutValidation("Authorization", authorization);
            return await app.GetTestClient().SendAsync(request, cancellationToken);
        }

        public sealed class ProviderState
        {
            public int Calls;
            public volatile bool Revoked;
        }

        [McpServerToolType]
        public sealed class TestTools
        {
            [McpServerTool(Name = "read")] public static string Read() => "ok";
            [McpServerTool(Name = "write")] public static string Write() => "ok";
            [McpServerTool(Name = "whoami")]
            public static string WhoAmI(ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "nobody";
        }

        [McpServerToolType]
        public sealed class AuthorizeTools
        {
            [McpServerTool(Name = "secured"), Authorize] public static string Secured() => "ok";
        }

        internal sealed class TestProvider(ProviderState state) : IMcpAccessProvider
        {
            public ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref state.Calls);
                if (state.Revoked)
                    return ValueTask.FromResult(McpAccessResult.Deny("revoked"));
                string[]? tools = request.Token switch
                {
                    // Static tools come from the catalogue, the dynamic one only by name.
                    "admin" => [.. request.Tools.Select(t => t.ProtocolTool.Name), "dynamic"],
                    "reader" => ["read", "whoami"],
                    "ghost-reader" => ["read", "ghost"],
                    "dynamic-only" => ["dynamic"],
                    "nothing" => [],
                    "throws" => throw new InvalidOperationException("store is down"),
                    _ => null,
                };
                if (request.Token == "null")
                    return ValueTask.FromResult<McpAccessResult>(null!);
                return ValueTask.FromResult(tools is null
                    ? McpAccessResult.Deny("unknown token")
                    : McpAccessResult.Allow(tools, [new Claim(ClaimTypes.NameIdentifier, request.Token)]));
            }
        }
    }
}
