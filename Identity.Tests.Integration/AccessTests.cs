namespace Identity.Tests.Integration;

using Duende.IdentityServer.Events;
using Identity.Auditing;
using Identity.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class AccessTests(IntegrationFixture fixture)
{
    [Fact]
    public async Task Admin_Unauthenticated_Redirects_To_Login()
    {
        using var client = AccountSession.NewClient(fixture);

        using var response = await client.GetAsync(AuthorizationNames.AdminFolder, TestContext.Current.CancellationToken);

        Assert.Equal(PageRoutes.Login, AccountSession.LocationPath(client, response));
    }

    [Fact]
    public async Task Manage_Unauthenticated_Redirects_To_Login()
    {
        using var client = AccountSession.NewClient(fixture);

        using var response = await client.GetAsync(AuthorizationNames.ManageFolder, TestContext.Current.CancellationToken);

        Assert.Equal(PageRoutes.Login, AccountSession.LocationPath(client, response));
    }

    [Fact]
    public async Task Admin_NonAdminRole_Redirects_To_AccessDenied()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync();
        using var client = await AccountSession.SignedInClientAsync(fixture, email, password);

        var accessDeniedPath = fixture.Factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(IdentityConstants.ApplicationScheme).AccessDeniedPath;

        using var response = await client.GetAsync(AuthorizationNames.AdminFolder, TestContext.Current.CancellationToken);

        Assert.Equal(accessDeniedPath.Value, AccountSession.LocationPath(client, response));
    }

    [Fact]
    public async Task SignIn_RaisesASecurityEventNamingTheUser()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync();
        var userId = await fixture.GetUserIdAsync(email);

        using var client = await AccountSession.SignedInClientAsync(fixture, email, password);

        var signedInUsers = fixture.Factory.SecurityEvents.Events.OfType<UserLoginSuccessEvent>().Select(x => x.SubjectId);
        Assert.Contains(userId.ToString(), signedInUsers);
    }

    [Fact]
    public async Task ManagePage_RaisesASecurityEventNamingTheUser()
    {
        var (email, password) = await fixture.CreateConfirmedUserAsync();
        var userId = await fixture.GetUserIdAsync(email);
        using var client = await AccountSession.SignedInClientAsync(fixture, email, password);

        using var response = await client.GetAsync(AuthorizationNames.ManageFolder, TestContext.Current.CancellationToken);

        var visitors = fixture.Factory.SecurityEvents.Events.OfType<PrivilegedPageEvent>().Select(x => x.SubjectId);
        Assert.Contains(userId.ToString(), visitors);
    }
}
