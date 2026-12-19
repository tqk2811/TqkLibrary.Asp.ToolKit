using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Extensions;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Options;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.AspNetCore.Tests.Infrastructure
{
    /// <summary>TestServer app with the recommended pipeline order and the sample controllers.</summary>
    public sealed class TestApp : IAsyncDisposable
    {
        readonly IHost _host;

        TestApp(IHost host)
        {
            _host = host;
            Api = new TestApi(host.GetTestServer().CreateHandler());
        }

        public TestApi Api { get; }

        /// <summary>Plain client of the test server, for reading a response while it streams.</summary>
        public HttpClient CreateClient() => new(_host.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost/") };

        public IServiceProvider Services => _host.Services;

        public static Task<TestApp> StartAsync(Action<TqkBatchOptions>? configure = null)
            => StartAsync(configure, typeof(ProductController), typeof(FileController));

        public static Task<TestApp> StartAsync(Action<TqkBatchOptions>? configure, params Type[] controllers)
            => StartAsync(configure, null, controllers);

        /// <param name="beforeBatch">Adds middlewares before <c>UseTqkBatch</c> (they run once per batch).</param>
        public static async Task<TestApp> StartAsync(Action<TqkBatchOptions>? configure, Action<IApplicationBuilder>? beforeBatch, params Type[] controllers)
        {
            IHost host = new HostBuilder()
                .ConfigureWebHost(web => web
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddControllers()
                            .ConfigureApplicationPartManager(m =>
                            {
                                foreach (var provider in m.FeatureProviders.OfType<ControllerFeatureProvider>().ToList()) m.FeatureProviders.Remove(provider);
                                m.FeatureProviders.Add(new SelectedControllerFeatureProvider(controllers));
                            })
                            .AddTqkApiEnvelope()
                            .AddApiContracts();
                        services.AddScoped<ScopedCounter>();
                        services.AddSingleton<DownloadGate>();
                        services.AddSingleton<ConcurrencyProbe>();
                        services.AddHttpContextAccessor();
                        services.AddAuthentication(TestAuthHandler.SchemeName)
                            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);
                        services.AddAuthorization();
                    })
                    .Configure(app =>
                    {
                        app.UseTqkRequestId();
                        beforeBatch?.Invoke(app);
                        app.UseTqkBatch(configure: configure);
                        app.UseTqkApiExceptionWrapper();
                        app.UseRouting();
                        app.UseAuthentication();
                        app.UseAuthorization();
                        app.UseEndpoints(e => e.MapControllers());
                    }))
                .Build();
            await host.StartAsync();
            return new TestApp(host);
        }

        public async ValueTask DisposeAsync()
        {
            Api.Dispose();
            await _host.StopAsync();
            _host.Dispose();
        }
    }
}
