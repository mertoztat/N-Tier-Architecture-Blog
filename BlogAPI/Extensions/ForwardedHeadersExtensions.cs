using Microsoft.AspNetCore.HttpOverrides;

namespace BlogAPI.Extensions;

/// <summary>
/// Makes the client IP (used by the rate limiter) the visitor's address when the API runs behind a reverse proxy
/// or load balancer, instead of the proxy's. Off by default: the X-Forwarded-For header is sent by the client, so
/// trusting it when the API is reachable directly would let anyone fake their IP and dodge the rate limits.
/// Turn it on (ForwardedHeaders:Enabled=true) only when every request goes through your proxy.
/// </summary>
public static class ForwardedHeadersExtensions
{
    private const string EnabledKey = "ForwardedHeaders:Enabled";

    public static IServiceCollection AddAppForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>(EnabledKey))
        {
            return services;
        }

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            // A proxy's address is usually not known in advance (containers, cloud load balancers), so any
            // sender is trusted: this is why it must only be enabled behind your own proxy.
            options.KnownNetworks.Clear();
            options.KnownProxies.Clear();

            // Trust one proxy hop: when a client adds its own X-Forwarded-For entries, only the one appended
            // by our proxy (the last) is used.
            options.ForwardLimit = configuration.GetValue<int?>("ForwardedHeaders:ForwardLimit") ?? 1;
        });

        return services;
    }

    /// <summary>Must run first in the pipeline, before anything that reads the client IP or the scheme.</summary>
    public static WebApplication UseAppForwardedHeaders(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>(EnabledKey))
        {
            app.UseForwardedHeaders();
        }

        return app;
    }
}
