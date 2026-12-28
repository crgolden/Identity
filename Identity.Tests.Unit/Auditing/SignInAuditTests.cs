namespace Identity.Tests.Unit.Auditing;

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Services;
using Identity.Auditing;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class SignInAuditTests
{
    [Fact]
    public async Task ASignIn_RaisesAnEventNamingTheUserAndTheMethod()
    {
        // Arrange
        var subject = Generated.NewUserId().ToString();
        var method = Generated.NewSchemeName();
        List<Event> raisedEvents = [];
        var events = new Mock<IEventService>(MockBehavior.Strict);
        events
            .Setup(x => x.RaiseAsync(It.IsAny<Event>(), It.IsAny<CancellationToken>()))
            .Callback<Event, CancellationToken>((raised, _) => raisedEvents.Add(raised))
            .Returns(Task.CompletedTask);
        await using var services = new ServiceCollection().AddSingleton(events.Object).BuildServiceProvider();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(JwtClaimTypes.Subject, subject), new Claim(JwtClaimTypes.AuthenticationMethod, method)],
            Generated.NewSchemeName()));
        var context = new CookieSignedInContext(
            new DefaultHttpContext { RequestServices = services },
            new AuthenticationScheme(Generated.NewSchemeName(), null, typeof(CookieAuthenticationHandler)),
            principal,
            new AuthenticationProperties(),
            new CookieAuthenticationOptions());

        // Act
        await SignInAudit.RaiseSignedIn(context);

        // Assert
        var signedIn = Assert.IsType<UserLoginSuccessEvent>(Assert.Single(raisedEvents));
        Assert.Equal(subject, signedIn.SubjectId);
        Assert.Equal(method, signedIn.Provider);
    }
}
