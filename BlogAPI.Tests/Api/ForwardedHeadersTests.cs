using System.Net;
using BlogAPI.Extensions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace BlogAPI.Tests.Api;

/// <summary>The rate limiter counts per client IP, so these check which IP it sees when X-Forwarded-For is sent.</summary>
public class ForwardedHeadersTests
{
    private static async Task<(WebApplication app, HttpClient client)> StartAsync(bool enabled)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ForwardedHeaders:Enabled"] = enabled.ToString() });
        builder.Services.AddAppForwardedHeaders(builder.Configuration);
        builder.Services.AddAppRateLimiting();

        var app = builder.Build();
        app.UseAppForwardedHeaders();
        app.UseRateLimiter();
        app.MapPost("/login", () => Results.Ok()).RequireRateLimiting(RateLimitPolicies.Login);
        await app.StartAsync();
        return (app, app.GetTestClient());
    }

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/login");
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        return (await client.SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task WhenDisabled_TheHeaderIsIgnored_SoAClientCannotFakeItsIp()
    {
        var (app, client) = await StartAsync(enabled: false);
        await using var _ = app;

        // Every request claims to come from a different address, but they all count as the same client.
        for (var i = 0; i < RateLimitingExtensions.LoginPermitLimit; i++)
            await LoginAsync(client, $"203.0.113.{i + 1}");

        (await LoginAsync(client, "203.0.113.200")).Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task WhenEnabled_EachForwardedAddressIsItsOwnVisitor()
    {
        var (app, client) = await StartAsync(enabled: true);
        await using var _ = app;

        for (var i = 0; i < RateLimitingExtensions.LoginPermitLimit; i++)
            await LoginAsync(client, "203.0.113.1");

        (await LoginAsync(client, "203.0.113.1")).Should().Be(HttpStatusCode.TooManyRequests); // same visitor: blocked
        (await LoginAsync(client, "203.0.113.2")).Should().Be(HttpStatusCode.OK);              // another visitor: fine
    }

    [Fact]
    public async Task WhenEnabled_OnlyTheEntryAddedByTheProxyIsTrusted()
    {
        var (app, client) = await StartAsync(enabled: true);
        await using var _ = app;

        // The attacker prepends a fresh fake address on every request; our proxy appends the real one (198.51.100.7).
        for (var i = 0; i < RateLimitingExtensions.LoginPermitLimit; i++)
            await LoginAsync(client, $"10.1.1.{i + 1}, 198.51.100.7");

        (await LoginAsync(client, "10.9.9.9, 198.51.100.7")).Should().Be(HttpStatusCode.TooManyRequests);
    }
}
