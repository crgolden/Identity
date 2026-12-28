namespace Identity.Logging;

using Serilog.Events;

internal static class DuendeAuthorizeNotice
{
    internal const string AuthorizeEndpointSourceContext = "Duende.IdentityServer.Endpoints.AuthorizeEndpoint";
    internal const string AuthorizeCallbackEndpointSourceContext = "Duende.IdentityServer.Endpoints.AuthorizeCallbackEndpoint";
    internal const string RequestValidationFailedMessage = "Request validation failed";

    private const string MessagePropertyName = "Message";

    private static IReadOnlyList<string> AuthorizeSourceContexts =>
    [
        AuthorizeEndpointSourceContext,
        AuthorizeCallbackEndpointSourceContext
    ];

    public static bool IsRequestValidationNotice(LogEvent logEvent)
    {
        var sourceContext = logEvent.SourceContextOrNull();

        return sourceContext is not null
               && AuthorizeSourceContexts.Contains(sourceContext, StringComparer.Ordinal)
               && logEvent.Properties.TryGetValue(MessagePropertyName, out var property)
               && property is ScalarValue { Value: string message }
               && string.Equals(message, RequestValidationFailedMessage, StringComparison.Ordinal);
    }
}
