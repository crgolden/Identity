namespace Identity.Tests.E2E.Infrastructure;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

internal sealed class EntryPointStoppedHost(IHost host) : IHost
{
    private readonly IHostApplicationLifetime _lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();

    public IServiceProvider Services => host.Services;

    public Task StartAsync(CancellationToken cancellationToken = default) => host.StartAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var registration = _lifetime.ApplicationStopped.Register(stopped.SetResult);
        _lifetime.StopApplication();
        await stopped.Task.WaitAsync(cancellationToken);
    }

    public void Dispose() => host.Dispose();
}
