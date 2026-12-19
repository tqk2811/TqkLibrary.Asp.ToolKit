using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace TqkLibrary.Asp.ToolKit.Auth.Api
{
    /// <summary>
    /// Resolves the keyed <see cref="SlidingSessionPolicy"/> of a scheme when the host starts (building it validates the
    /// options), so an invalid configuration fails the start instead of the first request.
    /// </summary>
    internal sealed class SlidingSessionPolicyStartupCheck : IHostedService
    {
        private readonly IServiceProvider _services;
        private readonly string _authenticationScheme;

        public SlidingSessionPolicyStartupCheck(IServiceProvider services, string authenticationScheme)
        {
            _services = services;
            _authenticationScheme = authenticationScheme;
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _services.GetRequiredKeyedService<SlidingSessionPolicy>(_authenticationScheme);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
