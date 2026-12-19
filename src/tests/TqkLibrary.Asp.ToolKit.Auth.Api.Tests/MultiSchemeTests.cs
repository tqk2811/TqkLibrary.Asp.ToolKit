using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using TqkLibrary.Asp.ToolKit.Auth.Api.Enums;
using TqkLibrary.Asp.ToolKit.Auth.Api.Extensions;
using TqkLibrary.Asp.ToolKit.Auth.Api.Interfaces;
using TqkLibrary.Asp.ToolKit.Auth.Api.Models;
using Xunit;

namespace TqkLibrary.Asp.ToolKit.Auth.Api.Tests
{
    /// <summary>
    /// Two session token schemes in one process, each with its own session table: the default scheme (non-keyed source)
    /// for users and <c>Admin</c> (keyed source) for admins.
    /// </summary>
    public class MultiSchemeTests
    {
        private const string Admin = "Admin";
        private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>One session table.</summary>
        public sealed class SessionTable
        {
            private int _calls;
            public int Calls => _calls;
            public ConcurrentDictionary<string, SessionAccessRecord> Sessions { get; } = new();
            public List<string> Touches { get; } = new();

            public Task<SessionAccessRecord?> GetAsync(string sessionId)
            {
                Interlocked.Increment(ref _calls);
                return Task.FromResult(Sessions.TryGetValue(sessionId, out var record) ? record : null);
            }

            public Task TouchAsync(string sessionId, DateTime lastAccessAt, DateTime expiresAt)
            {
                lock (Touches)
                    Touches.Add(sessionId);
                Sessions.AddOrUpdate(sessionId, _ => throw new InvalidOperationException(),
                    (_, old) => old with { LastAccessAt = lastAccessAt, ExpiresAt = expiresAt });
                return Task.CompletedTask;
            }

            public string SignIn(string sessionId, DateTime now, DateTime expiresAt, string userId)
            {
                var issued = SessionTokenCodec.Create(sessionId);
                Sessions[sessionId] = new SessionAccessRecord
                {
                    SessionId = sessionId, UserId = userId, SecretHash = issued.SecretHash, CreatedAt = now, ExpiresAt = expiresAt,
                    UserName = userId, Roles = [], Permissions = [],
                };
                return issued.Token;
            }
        }

        public sealed class UserTable { public SessionTable Table { get; } = new(); }
        public sealed class AdminTable { public SessionTable Table { get; } = new(); }

        /// <summary>Non-keyed source of the default scheme.</summary>
        public sealed class UserSource(UserTable table) : ISessionAccessSource
        {
            public Task<SessionAccessRecord?> GetAsync(string sessionId, CancellationToken cancellationToken) => table.Table.GetAsync(sessionId);
            public Task TouchAsync(string sessionId, DateTime lastAccessAt, DateTime expiresAt, CancellationToken cancellationToken)
                => table.Table.TouchAsync(sessionId, lastAccessAt, expiresAt);
        }

        /// <summary>Source of the Admin scheme, registered keyed by <c>AddTqkSessionToken&lt;AdminSource&gt;("Admin")</c>.</summary>
        public sealed class AdminSource(AdminTable table) : ISessionAccessSource
        {
            public Task<SessionAccessRecord?> GetAsync(string sessionId, CancellationToken cancellationToken) => table.Table.GetAsync(sessionId);
            public Task TouchAsync(string sessionId, DateTime lastAccessAt, DateTime expiresAt, CancellationToken cancellationToken)
                => table.Table.TouchAsync(sessionId, lastAccessAt, expiresAt);
        }

        private sealed class FakeDeviceKeyStore : IDeviceKeyStore
        {
            public List<string> Calls { get; } = new();

            public Task<bool> TrySetDeviceKeyAsync(string sessionId, string publicKeyJwk, string algorithm,
                DateTimeOffset now, DateTimeOffset? createdNotBefore, CancellationToken cancellationToken)
            {
                Calls.Add(sessionId);
                return Task.FromResult(true);
            }
        }

        private sealed class App : IAsyncDisposable
        {
            private readonly IHost _host;
            public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(Start));
            public HttpClient Client { get; private set; } = null!;
            public IServiceProvider Services => _host.Services;
            public SessionTable Users => Services.GetRequiredService<UserTable>().Table;
            public SessionTable Admins => Services.GetRequiredService<AdminTable>().Table;
            public SessionAccessCache Cache => Services.GetRequiredService<SessionAccessCache>();

            private App(Action<IServiceCollection>? configure)
            {
                _host = new HostBuilder()
                    .ConfigureWebHost(web => web
                        .UseTestServer()
                        .ConfigureServices(services =>
                        {
                            services.AddSingleton<TimeProvider>(Clock);
                            services.AddTqkApiAuth(o =>
                            {
                                o.SessionLifetimes = new SessionLifetimes(TimeSpan.FromDays(7));
                                o.SessionTouchInterval = TimeSpan.FromMinutes(10);
                            });
                            services.AddSingleton<UserTable>();
                            services.AddSingleton<AdminTable>();
                            services.AddScoped<ISessionAccessSource, UserSource>();
                            services.AddAuthentication(SessionTokenDefaults.AuthenticationScheme)
                                .AddTqkSessionToken()
                                .AddTqkSessionToken<AdminSource>(Admin, o => o.OnValidated = context =>
                                {
                                    context.Identity.AddClaim(new Claim(ClaimTypes.Role, "Admin"));
                                    return Task.CompletedTask;
                                });
                            services.AddAuthorization(o => o.AddPolicy(Admin, p => p.AddAuthenticationSchemes(Admin).RequireAuthenticatedUser().RequireRole("Admin")));
                            services.AddRouting();
                            configure?.Invoke(services);
                        })
                        .Configure(app =>
                        {
                            app.UseRouting();
                            app.UseAuthentication();
                            app.UseAuthorization();
                            app.UseEndpoints(e =>
                            {
                                e.MapGet("/user", (ClaimsPrincipal user) => Describe(user)).RequireAuthorization();
                                e.MapGet("/admin", (ClaimsPrincipal user) => Describe(user)).RequireAuthorization(Admin);
                            });
                        }))
                    .Build();
            }

            private static string Describe(ClaimsPrincipal user)
                => user.Identity!.AuthenticationType + "|" + string.Join(",", user.FindAll(ClaimTypes.Role).Select(c => c.Value)) + "|" + user.FindFirst("sub")?.Value;

            public static async Task<App> StartAsync(Action<IServiceCollection>? configure = null)
            {
                var app = new App(configure);
                await app._host.StartAsync();
                app.Client = app._host.GetTestClient();
                return app;
            }

            private DateTime Now => Clock.GetUtcNow().UtcDateTime;

            public string SignInUser(string sessionId = "s-1", string userId = "u-1")
                => Users.SignIn(sessionId, Now, Services.GetRequiredService<SlidingSessionPolicy>().GetInitialExpiry(Now), userId);

            public string SignInAdmin(string sessionId = "s-1", string userId = "u-1")
                => Admins.SignIn(sessionId, Now, (Services.GetKeyedService<SlidingSessionPolicy>(Admin) ?? Services.GetRequiredService<SlidingSessionPolicy>()).GetInitialExpiry(Now), userId);

            public Task<HttpResponseMessage> GetAsync(string token, string path)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, path);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return Client.SendAsync(request);
            }

            public async Task<string> BodyAsync(string token, string path)
            {
                using var response = await GetAsync(token, path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return await response.Content.ReadAsStringAsync();
            }

            public async ValueTask DisposeAsync()
            {
                Client.Dispose();
                await _host.StopAsync();
                _host.Dispose();
            }
        }

        [Fact]
        public async Task EachScheme_AcceptsOwnToken_AdminGetsRoleFromOnValidated()
        {
            await using var app = await App.StartAsync();

            Assert.Equal("SessionToken||u-1", await app.BodyAsync(app.SignInUser(), "/user"));
            Assert.Equal("Admin|Admin|a-1", await app.BodyAsync(app.SignInAdmin("a-s", "a-1"), "/admin"));
        }

        [Fact]
        public async Task CrossSchemeToken_RejectedBothWays()
        {
            await using var app = await App.StartAsync();
            var userToken = app.SignInUser("u-s");
            var adminToken = app.SignInAdmin("a-s");

            using var userOnAdmin = await app.GetAsync(userToken, "/admin");
            using var adminOnUser = await app.GetAsync(adminToken, "/user");

            Assert.Equal(HttpStatusCode.Unauthorized, userOnAdmin.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, adminOnUser.StatusCode);
            Assert.Contains("invalid_token", userOnAdmin.Headers.WwwAuthenticate.ToString());
            Assert.Contains("invalid_token", adminOnUser.Headers.WwwAuthenticate.ToString());
        }

        [Fact]
        public async Task SameSessionIdInBothTables_TokenOfOneTableRejectedByTheOther()
        {
            await using var app = await App.StartAsync();
            var userToken = app.SignInUser("s-1", "u-1");
            var adminToken = app.SignInAdmin("s-1", "u-1");

            // Warm both cache entries, then cross: a cache shared by session id would let each token pass on the other scheme.
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            using var userOnAdmin = await app.GetAsync(userToken, "/admin");
            using var adminOnUser = await app.GetAsync(adminToken, "/user");

            Assert.Equal(HttpStatusCode.Unauthorized, userOnAdmin.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, adminOnUser.StatusCode);
        }

        [Fact]
        public async Task Cache_PerScheme_InvalidationWithSchemeOnlyReloadsThatScheme()
        {
            await using var app = await App.StartAsync();
            var userToken = app.SignInUser("s-1", "u-1");
            var adminToken = app.SignInAdmin("s-1", "u-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((1, 1), (app.Users.Calls, app.Admins.Calls));

            app.Cache.InvalidateSession(Admin, "s-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((1, 2), (app.Users.Calls, app.Admins.Calls));

            app.Cache.InvalidateUser(Admin, "u-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((1, 3), (app.Users.Calls, app.Admins.Calls));

            app.Cache.InvalidateAll(Admin);
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((1, 4), (app.Users.Calls, app.Admins.Calls));

            app.Cache.InvalidateSession(SessionTokenDefaults.AuthenticationScheme, "s-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((2, 4), (app.Users.Calls, app.Admins.Calls));
        }

        [Fact]
        public async Task Cache_OverloadsWithoutScheme_InvalidateEveryScheme()
        {
            await using var app = await App.StartAsync();
            var userToken = app.SignInUser("s-1", "u-1");
            var adminToken = app.SignInAdmin("s-1", "u-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");

            app.Cache.InvalidateSession("s-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((2, 2), (app.Users.Calls, app.Admins.Calls));

            app.Cache.InvalidateUser("u-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");
            Assert.Equal((3, 3), (app.Users.Calls, app.Admins.Calls));
        }

        [Fact]
        public async Task Touch_SameSessionIdInBothSchemes_EachSchemeTouchesItsOwnTable()
        {
            await using var app = await App.StartAsync();
            var userToken = app.SignInUser("s-1");
            var adminToken = app.SignInAdmin("s-1");
            app.Clock.Advance(TimeSpan.FromMinutes(11));

            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");

            Assert.Equal(["s-1"], app.Users.Touches);
            Assert.Equal(["s-1"], app.Admins.Touches);
        }

        [Fact]
        public void Throttle_KeyedByScheme()
        {
            var throttle = new SessionTouchThrottle();
            var now = new DateTimeOffset(Start);

            Assert.True(throttle.TryBegin("A", "s-1", now, TimeSpan.FromMinutes(5)));
            Assert.True(throttle.TryBegin("B", "s-1", now, TimeSpan.FromMinutes(5)));
            Assert.False(throttle.TryBegin("A", "s-1", now, TimeSpan.FromMinutes(5)));

            throttle.Failed("B", "s-1", now.AddMinutes(1));
            Assert.False(throttle.TryBegin("A", "s-1", now.AddMinutes(2), TimeSpan.FromMinutes(5)));
            Assert.True(throttle.TryBegin("B", "s-1", now.AddMinutes(2), TimeSpan.FromMinutes(5)));
        }

        [Fact]
        public async Task KeyedPolicy_GivesAdminSchemeOwnLifetime_DefaultSchemeUnchanged()
        {
            await using var app = await App.StartAsync(s => s.AddTqkSlidingSessionPolicy(Admin, new SessionLifetimes(TimeSpan.FromHours(1))));
            var userToken = app.SignInUser("u-s");
            var adminToken = app.SignInAdmin("a-s");
            app.Clock.Advance(TimeSpan.FromMinutes(11));

            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");

            var now = app.Clock.GetUtcNow().UtcDateTime;
            Assert.Equal(now.AddDays(7), app.Users.Sessions["u-s"].ExpiresAt);
            Assert.Equal(now.AddHours(1), app.Admins.Sessions["a-s"].ExpiresAt);
        }

        [Fact]
        public async Task KeyedPolicy_InvalidAgainstGlobalTouchInterval_Throws()
        {
            // Validated at host start, not on the first request.
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => App.StartAsync(s => s.AddTqkSlidingSessionPolicy(Admin, new SessionLifetimes(TimeSpan.FromMinutes(5)))));
        }

        [Fact]
        public async Task CustomSchemeName_SchemeOverloadSharesEntriesWithHandler()
        {
            const string Custom = "MyTokens";
            await using var app = await App.StartAsync(s => s.AddAuthentication().AddTqkSessionToken<AdminSource>(Custom));
            var now = app.Clock.GetUtcNow().UtcDateTime;
            var token = app.Admins.SignIn("c-1", now, now.AddDays(1), "u-1");

            using var scope = app.Services.CreateScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Headers.Authorization = "Bearer " + token;
            Assert.True((await context.AuthenticateAsync(Custom)).Succeeded);
            Assert.Equal(1, app.Admins.Calls);

            var loads = 0;
            Task<SessionAccessRecord?> Load(CancellationToken _) { loads++; return Task.FromResult<SessionAccessRecord?>(null); }
            // The handler cached through the scheme overload: a hit here.
            Assert.NotNull(await app.Cache.GetAsync(Custom, "c-1", Load));
            Assert.Equal(0, loads);
            // The overload without a scheme is the DEFAULT scheme's entry: a miss.
            Assert.Null(await app.Cache.GetAsync("c-1", Load));
            Assert.Equal(1, loads);
        }

        [Fact]
        public async Task Challenge_IgnoresRejectionOfAnotherScheme()
        {
            await using var app = await App.StartAsync();
            using var scope = app.Services.CreateScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Features.Set(new SessionRejection(SessionRejectionReasons.InvalidToken, "x") { AuthenticationScheme = Admin });

            await context.ChallengeAsync(SessionTokenDefaults.AuthenticationScheme);

            Assert.Equal((int)HttpStatusCode.Unauthorized, context.Response.StatusCode);
            Assert.Equal("Bearer", context.Response.Headers.WWWAuthenticate.ToString());
            // Its own rejection still adds the error.
            // New scope: the handler instance is cached per scope.
            using var ownScope = app.Services.CreateScope();
            var own = new DefaultHttpContext { RequestServices = ownScope.ServiceProvider };
            own.Features.Set(new SessionRejection(SessionRejectionReasons.InvalidToken, "x") { AuthenticationScheme = SessionTokenDefaults.AuthenticationScheme });
            await own.ChallengeAsync(SessionTokenDefaults.AuthenticationScheme);
            Assert.Contains("invalid_token", own.Response.Headers.WWWAuthenticate.ToString());
        }

        // --- Device key registration ---------------------------------------------------------------------------------

        private sealed class RegistrarFixture : IDisposable
        {
            private readonly ServiceProvider _root;
            private readonly IServiceScope _scope;
            public FakeDeviceKeyStore UserStore { get; } = new();
            public FakeDeviceKeyStore AdminStore { get; } = new();

            public RegistrarFixture(bool adminStore = true)
            {
                var services = new ServiceCollection();
                services.AddLogging();
                services.AddTqkApiAuth(_ => { });
                services.AddSingleton<UserTable>();
                services.AddSingleton<AdminTable>();
                services.AddScoped<ISessionAccessSource, UserSource>();
                services.AddAuthentication(SessionTokenDefaults.AuthenticationScheme)
                    .AddTqkSessionToken()
                    .AddTqkSessionToken<AdminSource>(Admin);
                services.AddSingleton<IDeviceKeyStore>(UserStore);
                if (adminStore)
                    services.AddKeyedSingleton<IDeviceKeyStore>(Admin, AdminStore);
                _root = services.BuildServiceProvider();
                _scope = _root.CreateScope();
            }

            public IServiceProvider Provider => _scope.ServiceProvider;
            public SessionAccessCache Cache => _scope.ServiceProvider.GetRequiredService<SessionAccessCache>();

            public DeviceKeyRegistrar Registrar => _scope.ServiceProvider.GetRequiredService<DeviceKeyRegistrar>();

            public void Dispose()
            {
                _scope.Dispose();
                _root.Dispose();
            }
        }

        private static ClaimsPrincipal SessionUser(string scheme, string sid = "s-1")
            => new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "u-1"), new Claim("sid", sid)], scheme));

        private static string EcJwk()
        {
            using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var p = ec.ExportParameters(false);
            return "{\"kty\":\"EC\",\"crv\":\"P-256\",\"x\":\"" + Base64Url.EncodeToString(p.Q.X!) + "\",\"y\":\"" + Base64Url.EncodeToString(p.Q.Y!) + "\"}";
        }

        [Fact]
        public async Task DeviceKey_AdminToken_GoesToAdminStoreOnly_UserToken_ToNonKeyedStoreOnly()
        {
            using var f = new RegistrarFixture();

            Assert.Equal(DeviceKeyRegistrationResult.Registered, await f.Registrar.RegisterAsync(SessionUser(Admin, "a-1"), EcJwk(), "ES256"));
            Assert.Equal(DeviceKeyRegistrationResult.Registered, await f.Registrar.RegisterAsync(SessionUser(SessionTokenDefaults.AuthenticationScheme, "u-1"), EcJwk(), "ES256"));

            Assert.Equal(["a-1"], f.AdminStore.Calls);
            Assert.Equal(["u-1"], f.UserStore.Calls);
        }

        [Fact]
        public async Task DeviceKey_SchemeWithKeyedSourceButNoKeyedStore_ThrowsInsteadOfUsingOtherTable()
        {
            using var f = new RegistrarFixture(adminStore: false);

            await Assert.ThrowsAsync<InvalidOperationException>(() => f.Registrar.RegisterAsync(SessionUser(Admin), EcJwk(), "ES256"));
            Assert.Empty(f.UserStore.Calls);
        }

        /// <summary>Hides <see cref="IServiceProviderIsKeyedService"/> (and optionally keyed support) of the wrapped provider.</summary>
        private sealed class HidingProvider(IServiceProvider inner, bool keyedSupported) : IServiceProvider, IKeyedServiceProvider
        {
            public object? GetService(Type serviceType)
                => serviceType == typeof(IServiceProviderIsKeyedService) ? null : inner.GetService(serviceType);

            public object? GetKeyedService(Type serviceType, object? serviceKey)
                => keyedSupported ? ((IKeyedServiceProvider)inner).GetKeyedService(serviceType, serviceKey)
                    : throw new InvalidOperationException("keyed services are not supported");

            public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
                => GetKeyedService(serviceType, serviceKey) ?? throw new InvalidOperationException("no service");
        }

        private static DeviceKeyRegistrar NewRegistrar(RegistrarFixture f, bool keyedSupported)
            => new(new HidingProvider(f.Provider, keyedSupported), f.Cache, Microsoft.Extensions.Options.Options.Create(new ApiAuthOptions()), TimeProvider.System);

        [Fact]
        public async Task DeviceKey_KeyedSourceWithoutKeyedStore_Throws_EvenWhenIsKeyedServiceIsHidden()
        {
            using var f = new RegistrarFixture(adminStore: false);

            await Assert.ThrowsAsync<InvalidOperationException>(() => NewRegistrar(f, keyedSupported: true).RegisterAsync(SessionUser(Admin), EcJwk(), "ES256"));
            Assert.Empty(f.UserStore.Calls);
        }

        [Fact]
        public async Task DeviceKey_KeyedDetectionImpossible_RefusesNonDefaultScheme_AllowsDefault()
        {
            using var f = new RegistrarFixture(adminStore: false);
            var registrar = NewRegistrar(f, keyedSupported: false);

            await Assert.ThrowsAsync<InvalidOperationException>(() => registrar.RegisterAsync(SessionUser(Admin), EcJwk(), "ES256"));
            Assert.Empty(f.UserStore.Calls);
            Assert.Equal(DeviceKeyRegistrationResult.Registered, await registrar.RegisterAsync(SessionUser(SessionTokenDefaults.AuthenticationScheme), EcJwk(), "ES256"));
            Assert.Equal(["s-1"], f.UserStore.Calls);
        }

        [Fact]
        public async Task DeviceKey_ExplicitScheme_OtherSchemeIdentity_NoSession()
        {
            using var f = new RegistrarFixture();

            Assert.Equal(DeviceKeyRegistrationResult.NoSession,
                await f.Registrar.RegisterForSchemeAsync(SessionUser(SessionTokenDefaults.AuthenticationScheme), Admin, EcJwk(), "ES256"));
            Assert.Empty(f.AdminStore.Calls);
            Assert.Empty(f.UserStore.Calls);
        }

        [Fact]
        public async Task DeviceKey_Registered_InvalidatesOnlyThatSchemesCacheEntry()
        {
            await using var app = await App.StartAsync(s =>
            {
                s.AddSingleton<IDeviceKeyStore>(new FakeDeviceKeyStore());
                s.AddKeyedSingleton<IDeviceKeyStore>(Admin, new FakeDeviceKeyStore());
            });
            var userToken = app.SignInUser("s-1");
            var adminToken = app.SignInAdmin("s-1");
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");

            using (var scope = app.Services.CreateScope())
            {
                var registrar = scope.ServiceProvider.GetRequiredService<DeviceKeyRegistrar>();
                Assert.Equal(DeviceKeyRegistrationResult.Registered, await registrar.RegisterAsync(SessionUser(Admin), EcJwk(), "ES256"));
            }
            await app.BodyAsync(userToken, "/user");
            await app.BodyAsync(adminToken, "/admin");

            Assert.Equal((1, 2), (app.Users.Calls, app.Admins.Calls));
        }
    }
}
