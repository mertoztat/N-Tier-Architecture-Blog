using System.Net;
using System.Reflection;
using BlogAPI.Controllers;
using BlogAPI.Extensions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace BlogAPI.Tests.Api;

/// <summary>
/// Runs the real rate limiter configuration in a tiny in-memory web server. The endpoints are stand-ins that
/// only return 200, so these tests check the limits themselves; the last tests check that the real
/// controller actions are wired to the right policy.
/// </summary>
public class RateLimitingTests : IAsyncLifetime
{
    private WebApplication _app = default!;
    private HttpClient _client = default!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Services.AddAppRateLimiting();

        _app = builder.Build();
        // Lets a test pretend to be another visitor.
        _app.Use((context, next) =>
        {
            if (context.Request.Headers.TryGetValue("X-Test-Ip", out var ip))
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
            }
            return next();
        });
        _app.UseRateLimiter();
        _app.MapPost("/login", () => Results.Ok()).RequireRateLimiting(RateLimitPolicies.Login);
        _app.MapPost("/register", () => Results.Ok()).RequireRateLimiting(RateLimitPolicies.Register);
        _app.MapGet("/articles/{id}", (string id) => Results.Ok()).RequireRateLimiting(RateLimitPolicies.ArticleView);

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string ip = "10.0.0.1")
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-Test-Ip", ip);
        return _client.SendAsync(request);
    }

    private async Task<List<HttpStatusCode>> SendManyAsync(HttpMethod method, string url, int count, string ip = "10.0.0.1")
    {
        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < count; i++) codes.Add((await SendAsync(method, url, ip)).StatusCode);
        return codes;
    }

    [Fact]
    public async Task Login_AllowsTheLimitThenReturns429WithAMessageAndRetryAfter()
    {
        var allowed = await SendManyAsync(HttpMethod.Post, "/login", RateLimitingExtensions.LoginPermitLimit);
        var blocked = await SendAsync(HttpMethod.Post, "/login");

        allowed.Should().OnlyContain(c => c == HttpStatusCode.OK);
        blocked.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await blocked.Content.ReadAsStringAsync()).Should().Contain("Çok fazla istek");
        blocked.Headers.RetryAfter.Should().NotBeNull();
        blocked.Headers.RetryAfter!.Delta!.Value.TotalSeconds.Should().BeInRange(1, RateLimitingExtensions.LoginWindow.TotalSeconds);
    }

    [Fact]
    public async Task Login_CountsPerIp_SoAnotherVisitorIsNotBlocked()
    {
        await SendManyAsync(HttpMethod.Post, "/login", RateLimitingExtensions.LoginPermitLimit + 1, ip: "10.0.0.1");

        var other = await SendAsync(HttpMethod.Post, "/login", ip: "10.0.0.2");

        other.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Register_HasItsOwnStricterCounter()
    {
        // Using up the login limit must not block registering...
        await SendManyAsync(HttpMethod.Post, "/login", RateLimitingExtensions.LoginPermitLimit + 1);
        (await SendAsync(HttpMethod.Post, "/register")).StatusCode.Should().Be(HttpStatusCode.OK);

        // ...and register is limited on its own, to fewer requests.
        RateLimitingExtensions.RegisterPermitLimit.Should().BeLessThan(RateLimitingExtensions.LoginPermitLimit);
        var codes = await SendManyAsync(HttpMethod.Post, "/register", RateLimitingExtensions.RegisterPermitLimit + 1, ip: "10.0.0.9");
        codes.Take(RateLimitingExtensions.RegisterPermitLimit).Should().OnlyContain(c => c == HttpStatusCode.OK);
        codes.Last().Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task ArticleView_CountsPerArticle()
    {
        var first = await SendManyAsync(HttpMethod.Get, "/articles/aaa", RateLimitingExtensions.ArticleViewPermitLimit + 1);
        var otherArticle = await SendAsync(HttpMethod.Get, "/articles/bbb");

        first.Last().Should().Be(HttpStatusCode.TooManyRequests);
        otherArticle.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(typeof(AuthController), nameof(AuthController.Login), RateLimitPolicies.Login)]
    [InlineData(typeof(AuthController), nameof(AuthController.Register), RateLimitPolicies.Register)]
    [InlineData(typeof(ArticlesController), nameof(ArticlesController.Create), RateLimitPolicies.ArticleCreate)]
    [InlineData(typeof(ArticlesController), nameof(ArticlesController.GetById), RateLimitPolicies.ArticleView)]
    public void RealControllerActions_UseTheExpectedPolicy(Type controller, string action, string policy)
    {
        var attribute = controller.GetMethod(action)!.GetCustomAttribute<EnableRateLimitingAttribute>();

        attribute.Should().NotBeNull();
        attribute!.PolicyName.Should().Be(policy);
    }
}
