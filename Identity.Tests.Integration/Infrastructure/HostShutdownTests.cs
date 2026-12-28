namespace Identity.Tests.Integration.Infrastructure;

using System.Collections.Concurrent;
using Identity.Tests.E2E.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class HostShutdownTests
{
    [Fact]
    public async Task DisposingTheFactory_StopsTheApplicationOnce()
    {
        var recorder = new StopRecorder();
        await using (var configuredFactory = new IdentityWebApplicationFactory())
        {
            await using var factory = configuredFactory.WithWebHostBuilder(builder =>
                builder.ConfigureServices(services => services.AddSingleton<IHostedService>(recorder)));
            using var client = factory.CreateClient();
        }

        Assert.Single(recorder.Stops);
    }

    private sealed class StopRecorder : IHostedService
    {
        private readonly ConcurrentQueue<DateTimeOffset> _stops = new();

        public IReadOnlyCollection<DateTimeOffset> Stops => _stops;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken)
        {
            _stops.Enqueue(DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        }
    }
}
