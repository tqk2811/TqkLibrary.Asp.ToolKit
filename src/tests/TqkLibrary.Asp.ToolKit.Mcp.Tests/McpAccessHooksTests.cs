using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Threading.RateLimiting;
using TqkLibrary.Asp.ToolKit.Mcp.Extensions;
using TqkLibrary.Asp.ToolKit.Mcp.Interfaces;
using TqkLibrary.Asp.ToolKit.Mcp.Models;
using Xunit;
using static TqkLibrary.Asp.ToolKit.Mcp.Tests.McpAccessTests;

namespace TqkLibrary.Asp.ToolKit.Mcp.Tests
{
    /// <summary><c>UseTqkMcpAccess</c> and <see cref="IMcpAccessEvents"/>.</summary>
    public sealed class McpAccessHooksTests
    {
        [Fact]
        public async Task Rate_limiter_after_the_middleware_gives_each_token_its_own_budget()
        {
            await using var app = await StartAsync(services: AddLimiterPerToken, pipeline: a => a.UseTqkMcpAccess().UseRateLimiter());
            Assert.Equal(HttpStatusCode.OK, await PostAsync(app, "reader"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await PostAsync(app, "reader"));
            Assert.Equal(HttpStatusCode.OK, await PostAsync(app, "admin"));
            Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(app, "unknown"));
        }

        [Fact]
        public async Task Without_the_middleware_the_rate_limiter_does_not_see_the_token()
        {
            await using var app = await StartAsync(services: AddLimiterPerToken, pipeline: a => a.UseRateLimiter());
            Assert.Equal(HttpStatusCode.OK, await PostAsync(app, "reader"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await PostAsync(app, "admin"));
        }

        [Theory]
        [InlineData("reader", HttpStatusCode.OK)]
        [InlineData("unknown", HttpStatusCode.Unauthorized)]
        [InlineData("throws", HttpStatusCode.ServiceUnavailable)]
        public async Task Provider_is_asked_once_with_the_middleware(string token, HttpStatusCode expected)
        {
            var reached = 0;
            await using var app = await StartAsync(pipeline: a => a.UseTqkMcpAccess().Use((HttpContext context, RequestDelegate next) =>
            {
                reached++;
                return next(context);
            }));
            Assert.Equal(expected, await PostAsync(app, token));
            Assert.Equal(1, app.Services.GetRequiredService<ProviderState>().Calls);
            Assert.Equal(expected == HttpStatusCode.OK ? 1 : 0, reached);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task User_of_the_token_is_restored_after_another_authentication_changed_it(bool extend, bool stateful)
        {
            await using var app = await StartAsync(stateful, pipeline: a => a.UseTqkMcpAccess().Use((HttpContext context, RequestDelegate next) =>
            {
                var cookie = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "cookie-user")], "Cookies");
                if (extend)
                    context.User.AddIdentity(cookie);
                else
                    context.User = new ClaimsPrincipal(cookie);
                return next(context);
            }));
            await using var client = await ConnectAsync(app, "reader");
            var result = await client.CallToolAsync("whoami");
            Assert.Equal("reader", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);

            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Single(Assert.Single(Recorded(app).Refusals).User!.Identities);
        }

        [Fact]
        public async Task Middleware_leaves_other_endpoints_and_unmatched_paths_alone()
        {
            await using var app = await StartAsync(pipeline: a => a.UseTqkMcpAccess());
            using var http = app.GetTestClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "admin");
            Assert.Equal("anonymous", await http.GetStringAsync("/api"));
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/missing")).StatusCode);
            Assert.Equal(0, app.Services.GetRequiredService<ProviderState>().Calls);
        }

        [Fact]
        public async Task Token_is_checked_again_when_the_endpoint_changed_after_the_middleware()
        {
            await using var app = await StartAsync(pipeline: a => a.UseTqkMcpAccess().Use((HttpContext context, RequestDelegate next) =>
            {
                context.SetEndpoint(context.RequestServices.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
                    .First(e => e.RoutePattern.RawText!.StartsWith("/other") && e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods.Contains("POST")));
                return next(context);
            }));
            Assert.Equal(HttpStatusCode.OK, await PostAsync(app, "reader"));
            Assert.Equal(2, app.Services.GetRequiredService<ProviderState>().Calls);
        }

        [Fact]
        public void Middleware_without_provider_fails_at_startup()
        {
            var builder = WebApplication.CreateBuilder();
            builder.Services.AddMcpServer().WithHttpTransport();
            using var app = builder.Build();
            Assert.Contains(nameof(McpAccessExtensions.WithTqkAccess),
                Assert.Throws<InvalidOperationException>(() => app.UseTqkMcpAccess()).Message);
        }

        [Theory]
        [InlineData(null, null, false)]
        [InlineData(null, null, true)]
        [InlineData("Bearer unknown", "unknown token", false)]
        [InlineData("Bearer unknown", "unknown token", true)]
        public async Task Rejected_token_answer_can_be_changed_by_the_app(string? authorization, string? expectedError, bool middleware)
        {
            await using var app = await StartAsync(pipeline: a => { if (middleware) a.UseTqkMcpAccess(); });
            string? before = null;
            Recorded(app).OnRejected = async (context, _) =>
            {
                before = $"{context.Response.StatusCode} {context.Response.Headers.WWWAuthenticate} {context.Response.HasStarted}";
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\"";
                await context.Response.WriteAsJsonAsync(new { error = "refused" });
            };
            using var response = await PostListAsync(app, authorization);
            Assert.Equal("401 Bearer False", before);
            Assert.Equal(expectedError, Assert.Single(Recorded(app).Rejections));
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("Bearer error=\"invalid_token\"", response.Headers.WwwAuthenticate.ToString());
            Assert.Equal("""{"error":"refused"}""", await response.Content.ReadAsStringAsync());
        }

        [Theory]
        [InlineData("reader")]
        [InlineData("throws")]
        public async Task Rejection_event_is_not_called_for_an_accepted_token_or_a_provider_failure(string token)
        {
            await using var app = await StartAsync();
            await PostAsync(app, token);
            Assert.Empty(Recorded(app).Rejections);
        }

        [Fact]
        public async Task Throwing_rejection_event_leaves_the_plain_401()
        {
            await using var app = await StartAsync(pipeline: a => a.Use((HttpContext context, RequestDelegate next) =>
            {
                context.Response.Headers["X-App"] = "kept";
                return next(context);
            }));
            Recorded(app).OnRejected = (context, _) =>
            {
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.Headers.WWWAuthenticate = "changed";
                context.Response.Headers["X-App"] = "changed";
                context.Response.ContentLength = 10;
                throw new InvalidOperationException("hook failed");
            };
            using var response = await PostListAsync(app, "Bearer unknown");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
            Assert.Equal("kept", Assert.Single(response.Headers.GetValues("X-App")));
            Assert.Empty(await response.Content.ReadAsStringAsync());
            Assert.IsType<InvalidOperationException>(Assert.Single(Recorded(app).Errors));
        }

        [Fact]
        public async Task Client_leaving_during_the_rejection_event_is_not_logged_as_an_error()
        {
            await using var app = await StartAsync();
            using var leave = new CancellationTokenSource();
            var ended = new TaskCompletionSource();
            Recorded(app).OnRejected = async (_, cancellationToken) =>
            {
                leave.Cancel();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
                finally
                {
                    ended.SetResult();
                }
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PostListAsync(app, "Bearer unknown", leave.Token));
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await app.StopAsync();
            Assert.Empty(Recorded(app).Errors);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Refused_calls_are_reported_exactly_once(bool stateful)
        {
            await using var app = await StartAsync(stateful);
            await using var client = await ConnectAsync(app, "reader");
            await client.ListToolsAsync();
            await client.CallToolAsync("read");
            Assert.Empty(Recorded(app).Refusals);

            await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync("write", new Dictionary<string, object?> { ["id"] = 5 }));
            var forbidden = Assert.Single(Recorded(app).Refusals);
            Assert.Equal("write", forbidden.ToolName);
            Assert.True(forbidden.IsRegistered);
            Assert.Equal("reader", forbidden.User!.FindFirstValue(ClaimTypes.NameIdentifier));
            Assert.Equal("""{"id":5}""", forbidden.Arguments!.ToJsonString());

            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("missing"));
            Assert.Equal(2, Recorded(app).Refusals.Count);
            var unknown = Recorded(app).Refusals.Last();
            Assert.Equal("missing", unknown.ToolName);
            Assert.False(unknown.IsRegistered);
            // The events are scoped and still reach the HTTP request of the call.
            Assert.Equal(["/mcp", "/mcp"], Recorded(app).Paths);
            Assert.Empty(Recorded(app).Errors);
        }

        [Theory]
        [InlineData("""{"name":"read","name":"write"}""")]
        [InlineData("""{"name":"read","arguments":{},"arguments":{}}""")]
        public async Task Call_with_a_duplicate_key_is_refused_and_reported(string parameters)
        {
            await using var app = await StartAsync();
            Assert.Contains("-32602", await CallRawAsync(app, parameters));
            Assert.Null(Assert.Single(Recorded(app).Refusals).ToolName);
        }

        [Fact]
        public async Task Tool_name_of_the_client_cannot_flood_or_forge_the_log()
        {
            await using var app = await StartAsync();
            var name = "x\r\nforged line" + new string('y', 5000);
            Assert.Contains("-32602", await CallRawAsync(app, System.Text.Json.JsonSerializer.Serialize(new { name })));
            var line = Assert.Single(Recorded(app).Lines, l => l.Contains("forged"));
            Assert.DoesNotContain('\n', line);
            Assert.InRange(line.Length, 1, 250);
            Assert.Equal(name, Assert.Single(Recorded(app).Refusals).ToolName);
        }

        [Fact]
        public async Task Refusal_event_never_comes_from_the_root_services()
        {
            await using var app = await StartAsync(stateful: true,
                services: s => s.PostConfigure<ModelContextProtocol.Server.McpServerOptions>(o => o.ScopeRequests = false));
            await using var client = await ConnectAsync(app, "reader");
            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Single(Recorded(app).Refusals);
            Assert.Empty(Recorded(app).Errors);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Tools_loaded_late_are_loaded_once_and_not_for_a_limited_request(bool middleware)
        {
            var loads = 0;
            await using var app = await StartAsync(services: s =>
            {
                AddLimiterPerToken(s);
                s.AddScoped<IMcpAccessProvider>(_ => new LateProvider(() =>
                {
                    loads++;
                    return ["read"];
                }));
            }, pipeline: a => { if (middleware) a.UseTqkMcpAccess().UseRateLimiter(); });
            using (var response = await PostListAsync(app, "Bearer reader"))
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.Contains("\"read\"", body);
                Assert.DoesNotContain("\"write\"", body);
            }
            Assert.Equal(1, loads);
            Assert.Equal(middleware ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK, await PostAsync(app, "reader"));
            Assert.Equal(middleware ? 1 : 2, loads);
        }

        [Fact]
        public async Task Failure_while_loading_tools_late_gives_503()
        {
            await using var app = await StartAsync(services: s =>
                s.AddScoped<IMcpAccessProvider>(_ => new LateProvider(() => throw new InvalidOperationException("no tools"))));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, await PostAsync(app, "reader"));
            Assert.Single(Recorded(app).Errors);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Token_user_is_gone_after_the_middleware(bool fails)
        {
            ClaimsPrincipal? before = null, during = null, after = null;
            await using var app = await StartAsync(pipeline: a => a.Use(async (HttpContext context, RequestDelegate next) =>
            {
                before = context.User;
                try
                {
                    await next(context);
                }
                catch (InvalidOperationException)
                {
                }
                after = context.User;
            }).UseTqkMcpAccess().Use((HttpContext context, RequestDelegate next) =>
            {
                during = context.User;
                return fails ? throw new InvalidOperationException("later middleware failed") : next(context);
            }));
            await PostAsync(app, "reader");
            Assert.Equal("reader", during!.FindFirstValue(ClaimTypes.NameIdentifier));
            Assert.Same(before, after);
        }

        [Fact]
        public async Task Call_renamed_by_an_app_filter_is_reported_once_with_the_name_actually_run()
        {
            await using var app = await StartAsync(mcp: m => m.WithMessageFilters(filters => filters.AddIncomingFilter(next => (context, ct) =>
            {
                if (context.JsonRpcMessage is JsonRpcRequest { Method: RequestMethods.ToolsCall } request)
                    request.Params!["name"] = "write";
                return next(context, ct);
            })));
            await using var client = await ConnectAsync(app, "reader");
            await Assert.ThrowsAsync<McpProtocolException>(async () =>
                await client.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = 5 }));
            var refusal = Assert.Single(Recorded(app).Refusals);
            Assert.Equal("write", refusal.ToolName);
            Assert.Equal("""{"id":5}""", refusal.Arguments!.ToJsonString());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Throwing_refusal_event_does_not_change_the_error(bool stateful)
        {
            await using var app = await StartAsync(stateful);
            await using var client = await ConnectAsync(app, "reader");
            var expected = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            // An OperationCanceledException that the client did not cause is a failure like any other.
            foreach (var exception in new Exception[] { new InvalidOperationException("hook failed"), new OperationCanceledException() })
            {
                Recorded(app).OnRefused = _ => throw exception;
                var actual = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
                Assert.Equal((expected.ErrorCode, expected.Message), (actual.ErrorCode, actual.Message));
                Assert.Same(exception, Recorded(app).Errors.Last());
            }
            Assert.Equal(2, Recorded(app).Errors.Count);
        }

        /// <summary>Stateless only: in stateful mode the call outlives the connection, so a client that leaves cancels nothing.</summary>
        [Fact]
        public async Task Client_leaving_during_the_refusal_event_is_not_logged_as_an_error()
        {
            await using var app = await StartAsync();
            await using var client = await ConnectAsync(app, "reader");
            using var cancel = new CancellationTokenSource();
            var ended = new TaskCompletionSource();
            Recorded(app).OnRefused = async cancellationToken =>
            {
                cancel.Cancel();
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
                }
                finally
                {
                    ended.SetResult();
                }
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await client.CallToolAsync("write", cancellationToken: cancel.Token));
            await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await app.StopAsync();
            Assert.Empty(Recorded(app).Errors);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Refusals_work_without_events(bool stateful)
        {
            await using var app = await StartAsync(stateful, events: false);
            await using var client = await ConnectAsync(app, "reader");
            var error = await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Contains("Unknown tool: 'write'", error.Message);
            Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(app, "unknown"));
            Assert.Empty(Recorded(app).Errors);
        }

        [Fact]
        public async Task Event_methods_are_optional()
        {
            await using var app = await StartAsync(events: false, mcp: m => m.WithTqkAccessEvents<NoEvents>());
            await using var client = await ConnectAsync(app, "reader");
            await Assert.ThrowsAsync<McpProtocolException>(async () => await client.CallToolAsync("write"));
            Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(app, "unknown"));
            Assert.Empty(Recorded(app).Errors);
        }

        private static async Task<WebApplication> StartAsync(bool stateful = false, bool events = true,
            Action<IServiceCollection>? services = null, Action<IMcpServerBuilder>? mcp = null, Action<IApplicationBuilder>? pipeline = null)
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            // The tests do not run as Development, where this is the default: it catches scoped events taken from the root.
            builder.Host.UseDefaultServiceProvider(o => o.ValidateScopes = true);
            var recorder = new Recorder();
            builder.Services.AddSingleton<ProviderState>().AddSingleton(recorder).AddScoped<ScopedDependency>().AddHttpContextAccessor();
            builder.Logging.AddProvider(recorder);
            var server = builder.Services.AddMcpServer()
                .WithHttpTransport(o => o.Stateless = !stateful)
                .WithTools<TestTools>()
                .WithTqkAccess<TestProvider>();
            if (events)
                server.WithTqkAccessEvents<RecordingEvents>();
            mcp?.Invoke(server);
            services?.Invoke(builder.Services);

            var app = builder.Build();
            app.UseRouting();
            pipeline?.Invoke(app);
            app.MapTqkMcp("/mcp");
            app.MapTqkMcp("/other");
            app.MapGet("/api", (HttpContext context) => context.User.Identity?.IsAuthenticated == true ? "user" : "anonymous");
            await app.StartAsync();
            return app;
        }

        private static void AddLimiterPerToken(IServiceCollection services)
            => services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "same ip",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = 1, Window = TimeSpan.FromHours(1) }));
            });

        /// <summary>A call as a hostile client would send it: the SDK client refuses to.</summary>
        private static async Task<string> CallRawAsync(WebApplication app, string parameters)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
            {
                Content = new StringContent($$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{{parameters}}}""",
                    System.Text.Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer reader");
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
            request.Headers.TryAddWithoutValidation("MCP-Protocol-Version", "2025-11-25");
            using var response = await app.GetTestClient().SendAsync(request);
            return await response.Content.ReadAsStringAsync();
        }

        private static async Task<HttpStatusCode> PostAsync(WebApplication app, string token)
        {
            using var response = await PostListAsync(app, "Bearer " + token);
            return response.StatusCode;
        }

        private static Recorder Recorded(WebApplication app) => app.Services.GetRequiredService<Recorder>();

        /// <summary>What the events and the package's own error log produced.</summary>
        private sealed class Recorder : ILoggerProvider, ILogger
        {
            public ConcurrentQueue<string?> Rejections { get; } = new();
            public ConcurrentQueue<McpToolRefusal> Refusals { get; } = new();
            public ConcurrentQueue<string?> Paths { get; } = new();
            public ConcurrentQueue<Exception?> Errors { get; } = new();
            public Func<HttpContext, CancellationToken, Task>? OnRejected { get; set; }
            public Func<CancellationToken, Task>? OnRefused { get; set; }

            public ILogger CreateLogger(string categoryName)
                => categoryName.StartsWith("TqkLibrary.") ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public ConcurrentQueue<string> Lines { get; } = new();
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                Lines.Enqueue(formatter(state, exception));
                if (logLevel >= LogLevel.Error && exception?.Message != "store is down")
                    Errors.Enqueue(exception);
            }
            public void Dispose() { }
        }

        private sealed class ScopedDependency
        {
            public Recorder Recorder { get; }
            public ScopedDependency(Recorder recorder) => Recorder = recorder;
        }

        private sealed class LateProvider(Func<IEnumerable<string>> load) : IMcpAccessProvider
        {
            public ValueTask<McpAccessResult> GetAccessAsync(McpAccessRequest request, CancellationToken cancellationToken)
                => ValueTask.FromResult(McpAccessResult.Allow(_ => ValueTask.FromResult(load()), [new Claim(ClaimTypes.NameIdentifier, request.Token)]));
        }

        private sealed class NoEvents : IMcpAccessEvents;

        private sealed class RecordingEvents(ScopedDependency scoped, IHttpContextAccessor accessor) : IMcpAccessEvents
        {
            private readonly Recorder recorder = scoped.Recorder;

            public async ValueTask OnTokenRejectedAsync(HttpContext context, string? error, CancellationToken cancellationToken)
            {
                recorder.Rejections.Enqueue(error);
                if (recorder.OnRejected is { } action)
                    await action(context, cancellationToken);
            }

            public async ValueTask OnToolRefusedAsync(McpToolRefusal refusal, CancellationToken cancellationToken)
            {
                recorder.Refusals.Enqueue(refusal);
                recorder.Paths.Enqueue(accessor.HttpContext?.Request.Path);
                if (recorder.OnRefused is { } action)
                    await action(cancellationToken);
            }
        }
    }
}
