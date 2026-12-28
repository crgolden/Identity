namespace Identity.Tests.Integration.Security;

using System.Net;
using Identity.RateLimiting;
using Identity.Tests.E2E.Infrastructure;
using Identity.Tests.Integration.Infrastructure;
using Identity.Tests.Integration.Oidc;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class CallerRateLimitTests
{
    private const int OneRequest = 1;

    [Fact]
    public async Task ProtocolEndpoint_CallerOverTheLimit_IsRefusedBeforeIdentityServerAnswers()
    {
        await using var factory = new IdentityWebApplicationFactory
        {
            CallerRateLimits = new CallerRateLimitOptions(OneRequest, OneRequest),
        };
        using var client = factory.CreateClient();
        using var served = await client.GetAsync(OidcDiscoveryConstants.DiscoveryPath, TestContext.Current.CancellationToken);

        using var refused = await client.GetAsync(OidcDiscoveryConstants.DiscoveryPath, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
    }

    [Fact]
    public async Task RefusedCaller_IsToldHowLongToWait()
    {
        await using var factory = new IdentityWebApplicationFactory
        {
            CallerRateLimits = new CallerRateLimitOptions(OneRequest, OneRequest),
        };
        using var client = factory.CreateClient();
        using var served = await client.GetAsync(OidcDiscoveryConstants.DiscoveryPath, TestContext.Current.CancellationToken);

        using var refused = await client.GetAsync(OidcDiscoveryConstants.DiscoveryPath, TestContext.Current.CancellationToken);

        Assert.Null(served.Headers.RetryAfter);
        var wait = Assert.NotNull(refused.Headers.RetryAfter?.Delta);
        Assert.InRange(wait, TimeSpan.Zero, TimeSpan.FromMinutes(HostingConstants.RateLimiterWindowMinutes));
    }
}
