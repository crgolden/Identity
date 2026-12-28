namespace Identity.Auditing;

using Duende.IdentityServer.Events;

public sealed class PrivilegedPageEvent : Event
{
    internal const int EventId = 100_000;

    internal const string EventCategory = "Privileged page";

    internal const string EventName = "Privileged page request";

    public PrivilegedPageEvent(bool succeeded)
        : base(EventCategory, EventName, succeeded ? EventTypes.Success : EventTypes.Failure, EventId)
    {
    }

    public string? SubjectId { get; init; }

    public required string Page { get; init; }

    public required string Method { get; init; }

    public string? Handler { get; init; }

    public required IReadOnlyDictionary<string, string?> RouteValues { get; init; }
}
