namespace Identity.Tests.E2E.Infrastructure;

using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.EntityFramework.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

public sealed class TestClientHelper(PlaywrightFixture fixture)
{
    public async Task<string> SeedConsentClientAsync()
    {
        var clientId = $"test-{Guid.NewGuid():N}";

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var openidResource = await db.IdentityResources.FirstOrDefaultAsync(
            r => r.Name == IdentityServerConstants.StandardScopes.OpenId);
        if (openidResource == null)
        {
            db.IdentityResources.Add(new IdentityResource
            {
                Name = IdentityServerConstants.StandardScopes.OpenId,
                DisplayName = Generated.NewDisplayName(),
                Required = false,
                UserClaims = [new() { Type = JwtClaimTypes.Subject }],
            });
        }
        else if (openidResource.Required)
        {
            openidResource.Required = false;
        }

        if (!await db.IdentityResources.AnyAsync(r => r.Name == IdentityServerConstants.StandardScopes.Profile))
        {
            db.IdentityResources.Add(new IdentityResource
            {
                Name = IdentityServerConstants.StandardScopes.Profile,
                DisplayName = Generated.NewDisplayName(),
                UserClaims =
                [
                    new() { Type = JwtClaimTypes.Name },
                    new() { Type = JwtClaimTypes.Email },
                ],
            });
        }

        db.Clients.Add(new Client
        {
            ClientId = clientId,
            ClientName = Generated.NewDisplayName(),
            ProtocolType = IdentityServerConstants.ProtocolTypes.OpenIdConnect,
            RequireConsent = true,
            RequireClientSecret = false,
            RequirePkce = false,
            AllowedGrantTypes = [new() { GrantType = OidcConstants.GrantTypes.AuthorizationCode }],
            RedirectUris = [new() { RedirectUri = OidcStandardConstants.LoopbackRedirectUri }],
            AllowedScopes = [new() { Scope = IdentityServerConstants.StandardScopes.OpenId }],
        });

        await db.SaveChangesAsync();
        return clientId;
    }
}
