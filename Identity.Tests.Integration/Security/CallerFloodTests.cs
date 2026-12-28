namespace Identity.Tests.Integration.Security;

using System.Collections.Concurrent;
using System.Net;
using Identity.RateLimiting;
using Identity.Tests.E2E.Infrastructure;
using Identity.Tests.Integration.Infrastructure;
using Identity.Tests.Integration.Oidc;
using static Identity.Tests.Integration.Security.CallerFloodConstants;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class CallerFloodTests : IAsyncLifetime
{
    private readonly CallerRateLimitOptions _limits;
    private readonly IdentityWebApplicationFactory _factory;
    private HttpClient? _client;

    public CallerFloodTests()
    {
        var credentialLimit = Random.Shared.Next(LowestCredentialLimit, HighestCredentialLimit);
        _limits = new CallerRateLimitOptions(credentialLimit * RequestLimitMultiple, credentialLimit);
        _factory = new IdentityWebApplicationFactory { CallerRateLimits = _limits };
    }

    private HttpClient Client =>
        _client ?? throw new InvalidOperationException("The client is not available until InitializeAsync has run.");

    public ValueTask InitializeAsync()
    {
        _client = _factory.CreateClient();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task CallerAtTheLimit_IsNeverRefused()
    {
        var answers = await SendAsync(HttpMethod.Get, OidcDiscoveryConstants.DiscoveryPath, _limits.RequestsPerMinute);

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer));
    }

    [Fact]
    public async Task CallerFloodingDiscovery_IsHeldToTheRequestLimit()
    {
        var answers = await SendAsync(HttpMethod.Get, OidcDiscoveryConstants.DiscoveryPath, _limits.RequestsPerMinute * FloodMultiple);

        Assert.InRange(
            answers.Count(answer => answer == HttpStatusCode.OK),
            _limits.RequestsPerMinute,
            _limits.RequestsPerMinute * WindowsAFloodCanTouch);
        Assert.All(
            answers.Where(answer => answer != HttpStatusCode.OK),
            answer => Assert.Equal(HttpStatusCode.TooManyRequests, answer));
    }

    [Fact]
    public async Task CallerGuessingAtTheTokenEndpoint_IsHeldToTheCredentialLimit()
    {
        var answers = await SendAsync(HttpMethod.Post, OidcDiscoveryConstants.TokenPath, _limits.CredentialRequestsPerMinute * FloodMultiple);

        Assert.InRange(
            answers.Count(answer => answer == HttpStatusCode.BadRequest),
            _limits.CredentialRequestsPerMinute,
            _limits.CredentialRequestsPerMinute * WindowsAFloodCanTouch);
        Assert.All(
            answers.Where(answer => answer != HttpStatusCode.BadRequest),
            answer => Assert.Equal(HttpStatusCode.TooManyRequests, answer));
    }

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<IReadOnlyCollection<HttpStatusCode>> SendAsync(HttpMethod method, string path, int requests)
    {
        var answers = new ConcurrentBag<HttpStatusCode>();

        await Parallel.ForEachAsync(
            Enumerable.Range(0, requests),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = ConcurrentRequests,
                CancellationToken = TestContext.Current.CancellationToken
            },
            async (_, ct) =>
            {
                using var request = new HttpRequestMessage(method, path);
                using var response = await Client.SendAsync(request, ct);
                answers.Add(response.StatusCode);
            });

        return answers;
    }
}
