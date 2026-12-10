using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PollSurvey.Api.Security;
using Xunit;

namespace PollSurvey.IntegrationTests;

public sealed class HostingReadinessTests
{
    [Theory]
    [InlineData("192.0.2.10", "192.0.2.10", 200)]
    [InlineData("192.0.2.10", "192.0.2.11", 403)]
    [InlineData(null, "192.0.2.10", 403)]
    public async Task SignalRNegotiationHonorsSchemeOnlyFromConfiguredProxy(
        string? knownProxy, string peerAddress, int expectedStatus)
    {
        using var factory = CreateHost(builder =>
        {
            if (knownProxy is not null)
            {
                builder.UseSetting("ReverseProxy:KnownProxies:0", knownProxy);
            }
        });

        var response = await factory.Server.SendAsync(context =>
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse(peerAddress);
            context.Request.Scheme = "http";
            context.Request.Host = new HostString("pollsurvey.test");
            context.Request.Path = "/hubs/polls/negotiate";
            context.Request.QueryString = new QueryString("?negotiateVersion=1");
            context.Request.Method = HttpMethods.Post;
            context.Request.Headers.Origin = "https://pollsurvey.test";
            context.Request.Headers["X-Forwarded-Proto"] = "https";
            context.Request.Headers["X-Forwarded-For"] = "192.0.2.20";
        }, TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, response.Response.StatusCode);
    }

    [Fact]
    public async Task LivenessDoesNotDependOnDatabaseConfiguration()
    {
        using var factory = CreateHost(builder => builder.UseSetting("ConnectionStrings:PollSurvey", ""));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://pollsurvey.test")
        });
        var cancellationToken = TestContext.Current.CancellationToken;

        using var live = await client.GetAsync("/health/live", cancellationToken);
        using var ready = await client.GetAsync("/health/ready", cancellationToken);
        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("Unhealthy", await ready.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.NotFound, openApi.StatusCode);
    }

    [Fact]
    public void VoterCookieRemainsValidAcrossHostsUsingSameKeyRing()
    {
        var directory = Directory.CreateTempSubdirectory("pollsurvey-test-keys-");
        try
        {
            using var first = CreateHost(builder => builder.UseSetting("DataProtection:KeyRingPath", directory.FullName));
            var issuingRequest = new DefaultHttpContext();
            issuingRequest.Request.Scheme = "https";
            first.Services.GetRequiredService<PollVoterCookie>().EnsureIssued(issuingRequest);

            var cookie = issuingRequest.Response.Headers.SetCookie.ToString().Split(';')[0];
            var readingRequest = new DefaultHttpContext();
            readingRequest.Request.Headers.Cookie = cookie;
            var initialHash = first.Services.GetRequiredService<PollVoterCookie>().GetVoterHash(readingRequest.Request);
            Assert.NotNull(initialHash);

            using var second = CreateHost(builder => builder.UseSetting("DataProtection:KeyRingPath", directory.FullName));
            var restoredHash = second.Services.GetRequiredService<PollVoterCookie>().GetVoterHash(readingRequest.Request);
            Assert.Equal(initialHash, restoredHash);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static WebApplicationFactory<Program> CreateHost(Action<IWebHostBuilder> configure) =>
        new HostingTestFactory(configure);

    private sealed class HostingTestFactory(Action<IWebHostBuilder> configure) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("PollExpiry:Enabled", "false");
            configure(builder);
        }
    }
}
