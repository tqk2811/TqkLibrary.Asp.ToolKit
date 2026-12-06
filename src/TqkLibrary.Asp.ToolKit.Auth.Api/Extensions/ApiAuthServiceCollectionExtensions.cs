using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TqkLibrary.Asp.ToolKit.Auth.Api.Interfaces;

namespace TqkLibrary.Asp.ToolKit.Auth.Api.Extensions
{
    /// <summary>Service registration of the API auth package.</summary>
    public static class ApiAuthServiceCollectionExtensions
    {
        /// <summary>
        /// Registers <see cref="ApiAuthOptions"/> (validated at startup), <see cref="SessionAccessCache"/>,
        /// <see cref="SlidingSessionPolicy"/> and <see cref="DeviceKeyRegistrar"/> (scoped). The app must register its
        /// <see cref="ISessionAccessSource"/> and add the scheme with <see cref="AddTqkSessionToken"/>; for device binding
        /// (DBSC) also its <see cref="IDeviceKeyStore"/>.
        /// </summary>
        public static IServiceCollection AddTqkApiAuth(this IServiceCollection services, Action<ApiAuthOptions> configure)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configure);
            services.AddOptions<ApiAuthOptions>()
                .Configure(configure)
                .Validate(options =>
                {
                    options.Validate();
                    return true;
                })
                .ValidateOnStart();
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<SessionAccessCache>();
            services.TryAddSingleton<SlidingSessionPolicy>();
            services.TryAddSingleton<SessionTouchThrottle>();
            services.TryAddScoped<DeviceKeyRegistrar>();
            return services;
        }

        /// <summary>
        /// Adds the opaque session token scheme (<see cref="SessionTokenAuthenticationHandler"/>): reads
        /// <c>Authorization: Bearer {sessionId}.{secret}</c>, checks it against <see cref="ISessionAccessSource"/> and
        /// slides the session expiry. Requires <see cref="AddTqkApiAuth"/>.
        /// </summary>
        public static AuthenticationBuilder AddTqkSessionToken(this AuthenticationBuilder builder,
            Action<SessionTokenAuthenticationOptions>? configure = null,
            string authenticationScheme = SessionTokenDefaults.AuthenticationScheme)
        {
            ArgumentNullException.ThrowIfNull(builder);
            return builder.AddScheme<SessionTokenAuthenticationOptions, SessionTokenAuthenticationHandler>(
                authenticationScheme, configure);
        }

        /// <summary>
        /// Adds a session token scheme named <paramref name="authenticationScheme"/> that reads its OWN session table:
        /// registers <typeparamref name="TSource"/> as the scoped <see cref="ISessionAccessSource"/> keyed by the scheme
        /// name (the handler prefers it over the non-keyed source). Use it for each extra scheme (for example
        /// <c>"Admin"</c>) next to the default one. For device binding (DBSC) of that scheme also register an
        /// <see cref="IDeviceKeyStore"/> keyed by the same name; for other lifetimes use
        /// <see cref="AddTqkSlidingSessionPolicy"/>. Requires <see cref="AddTqkApiAuth"/>.
        /// </summary>
        public static AuthenticationBuilder AddTqkSessionToken<TSource>(this AuthenticationBuilder builder,
            string authenticationScheme, Action<SessionTokenAuthenticationOptions>? configure = null)
            where TSource : class, ISessionAccessSource
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            builder.Services.AddKeyedScoped<ISessionAccessSource, TSource>(authenticationScheme);
            return builder.AddTqkSessionToken(configure, authenticationScheme);
        }

        /// <summary>
        /// Gives scheme <paramref name="authenticationScheme"/> its own session lifetimes: registers a
        /// <see cref="SlidingSessionPolicy"/> keyed by the scheme name, built from <see cref="ApiAuthOptions"/> with
        /// <paramref name="sessionLifetimes"/> and <paramref name="maxSessionLifetime"/> replaced (validated at host start,
        /// like <see cref="ApiAuthOptions.Validate"/>: an invalid combination fails the start instead of the first request). The handler uses it for that scheme; resolve the same keyed policy
        /// at sign-in (<c>[FromKeyedServices("Admin")] SlidingSessionPolicy</c>) to compute the initial expiry. Other
        /// options (touch interval, cache lifetime, claim types) stay global.
        /// </summary>
        public static IServiceCollection AddTqkSlidingSessionPolicy(this IServiceCollection services, string authenticationScheme,
            SessionLifetimes sessionLifetimes, TimeSpan? maxSessionLifetime = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentException.ThrowIfNullOrEmpty(authenticationScheme);
            ArgumentNullException.ThrowIfNull(sessionLifetimes);
            services.AddKeyedSingleton(authenticationScheme, (sp, _) =>
            {
                var options = sp.GetRequiredService<IOptions<ApiAuthOptions>>().Value.WithLifetimes(sessionLifetimes, maxSessionLifetime);
                options.Validate();
                return new SlidingSessionPolicy(Options.Create(options));
            });
            // Resolve the policy when the host starts so an invalid combination fails the start, not the first request.
            services.AddSingleton<IHostedService>(sp => new SlidingSessionPolicyStartupCheck(sp, authenticationScheme));
            return services;
        }
    }
}
