namespace Identity.Tests.E2E.Infrastructure;

using Duende.IdentityServer;

internal static class OidcStandardConstants
{
    internal const string LoopbackRedirectUri = "https://localhost:9999/callback";

    internal const string LoopbackHost = "localhost:9999";

    internal const string AuthorizeCallbackPath = "/" + IdentityServerConstants.ProtocolRoutePaths.AuthorizeCallback;

    internal const string ClaimValueTrue = "true";

    internal const string ClaimValueFalse = "false";
}
