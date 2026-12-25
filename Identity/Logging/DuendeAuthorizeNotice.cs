namespace Identity.Logging;

using Serilog.Events;

internal static class DuendeAuthorizeNotice
{
    internal const string AuthorizeEndpointSourceContext = "Duende.IdentityServer.Endpoints.AuthorizeEndpoint";
    internal const string AuthorizeCallbackEndpointSourceContext = "Duende.IdentityServer.Endpoints.AuthorizeCallbackEndpoint";
    internal const string RequestValidationFailedMessage = "Request validation failed";

    internal static IReadOnlyList<string> AuthorizeSourceContexts =>
    [
        AuthorizeEndpointSourceContext,
        AuthorizeCallbackEndpointSourceContext
    ];

    public static bool IsRequestValidationNotice(LogEvent logEvent)
    {
        var sourceContext = logEvent.SourceContextOrNull();

        return sourceContext is not null
               && AuthorizeSourceContexts.Contains(sourceContext, StringComparer.Ordinal)
               && string.Equals(logEvent.MessageTemplate.Text, RequestValidationFailedMessage, StringComparison.Ordinal);
    }
}
