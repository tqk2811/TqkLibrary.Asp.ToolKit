using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Reflection;
using TqkLibrary.Asp.ToolKit.Http.AspNetCore.Extensions;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Clients;
using TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Controllers;
using TqkLibrary.Asp.ToolKit.ViewModels.AspNetCore.Extensions;

namespace TqkLibrary.Asp.ToolKit.Http.Generator.Tests.Infrastructure
{
    /// <summary>TestServer app serving <see cref="ItemController"/> through the contract convention and the batch endpoint.</summary>
    public sealed class TestApp : IAsyncDisposable
    {
        readonly IHost _host;

        TestApp(IHost host)
        {
            _host = host;
            Client = new ItemClient(new HttpClient(host.GetTestServer().CreateHandler()) { BaseAddress = new Uri("http://localhost/") });
        }

        public ItemClient Client { get; }

        public static async Task<TestApp> StartAsync()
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
                                m.FeatureProviders.Add(new OnlyItemController());
                            })
                            .AddTqkApiEnvelope()
                            .AddApiContracts();
                    })
                    .Configure(app =>
                    {
                        app.UseTqkRequestId();
                        app.UseTqkBatch();
                        app.UseTqkApiExceptionWrapper();
                        app.UseRouting();
                        app.UseEndpoints(e => e.MapControllers());
                    }))
                .Build();
            await host.StartAsync();
            return new TestApp(host);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _host.StopAsync();
            _host.Dispose();
        }

        sealed class OnlyItemController : IApplicationFeatureProvider<ControllerFeature>
        {
            public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
                => feature.Controllers.Add(typeof(ItemController).GetTypeInfo());
        }
    }
}
