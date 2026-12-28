namespace Identity.Tests.E2E.Infrastructure;

using System.Collections.Concurrent;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Services;

public sealed class RecordingEventSink : IEventSink
{
    private readonly ConcurrentQueue<Event> _events = [];

    public IReadOnlyCollection<Event> Events => _events;

    public Task PersistAsync(Event evt, CancellationToken ct)
    {
        _events.Enqueue(evt);
        return Task.CompletedTask;
    }
}
