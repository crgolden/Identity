namespace Identity.Tests.E2E.Infrastructure;

using Duende.IdentityModel;
using Duende.IdentityServer;
using Identity.Tests.Integration.Oidc;

internal static class AuthorizeRequest
{
    internal static string Url(string clientId, string redirectUri, string state) =>
        $"{OidcDiscoveryConstants.AuthorizePath}" +
        $"?{OidcConstants.AuthorizeRequest.ClientId}={Uri.EscapeDataString(clientId)}" +
        $"&{OidcConstants.AuthorizeRequest.RedirectUri}={Uri.EscapeDataString(redirectUri)}" +
        $"&{OidcConstants.AuthorizeRequest.ResponseType}={OidcConstants.ResponseTypes.Code}" +
        $"&{OidcConstants.AuthorizeRequest.Scope}={IdentityServerConstants.StandardScopes.OpenId}" +
        $"&{OidcConstants.AuthorizeRequest.State}={Uri.EscapeDataString(state)}";
}
