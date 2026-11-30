using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace BlogAPI.Extensions;

/// <summary>Names used with [EnableRateLimiting(...)].</summary>
public static class RateLimitPolicies
{
    public const string Login = "Login";
    public const string Register = "Register";
    public const string ArticleCreate = "ArticleCreate";
    public const string ArticleView = "ArticleView";
}

/// <summary>
/// All rate limiting rules in one place. Limits are per fixed window and the counters live in memory,
/// so they reset on restart and are not shared between servers.
/// The client IP comes from the connection: behind a proxy / load balancer, call UseForwardedHeaders first
/// or every visitor looks like the proxy.
/// </summary>
public static class RateLimitingExtensions
{
    // Login: 10 attempts per minute per IP. Account lockout (5 wrong passwords) protects one account;
    // this protects against one IP trying many accounts.
    public const int LoginPermitLimit = 10;
    public static readonly TimeSpan LoginWindow = TimeSpan.FromMinutes(1);

    // Register: 5 accounts per 10 minutes per IP.
    public const int RegisterPermitLimit = 5;
    public static readonly TimeSpan RegisterWindow = TimeSpan.FromMinutes(10);

    // Creating articles: 5 per minute per user.
    public const int ArticleCreatePermitLimit = 5;
    public static readonly TimeSpan ArticleCreateWindow = TimeSpan.FromMinutes(1);

    // Detail page: 5 views per 5 minutes per visitor (IP) and article, so refreshing the page in a loop
    // cannot inflate ViewCount. Reading other articles is not affected.
    public const int ArticleViewPermitLimit = 5;
    public static readonly TimeSpan ArticleViewWindow = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy(RateLimitPolicies.Login, context =>
                FixedWindow(ClientIp(context), LoginPermitLimit, LoginWindow));

            options.AddPolicy(RateLimitPolicies.Register, context =>
                FixedWindow(ClientIp(context), RegisterPermitLimit, RegisterWindow));

            options.AddPolicy(RateLimitPolicies.ArticleCreate, context =>
                FixedWindow(context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? ClientIp(context),
                    ArticleCreatePermitLimit, ArticleCreateWindow));

            options.AddPolicy(RateLimitPolicies.ArticleView, context =>
                FixedWindow($"{ClientIp(context)}|{context.Request.RouteValues["id"]}",
                    ArticleViewPermitLimit, ArticleViewWindow));

            options.OnRejected = async (context, token) =>
            {
                var response = context.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;

                // Tells well-behaved clients how long to wait.
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                }

                await response.WriteAsJsonAsync(new
                {
                    title = "Çok fazla istek",
                    status = StatusCodes.Status429TooManyRequests,
                    detail = "Çok fazla istek gönderdiniz. Lütfen biraz bekleyip tekrar deneyin."
                }, token);
            };
        });

        return services;
    }

    private static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static RateLimitPartition<string> FixedWindow(string key, int permitLimit, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = window,
            QueueLimit = 0
        });
}
