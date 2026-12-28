namespace Identity.Tests.Unit.Auditing;

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Identity.Auditing;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class AuditedTokenCreationTests : IDisposable
{
    private readonly TelemetryHarness _harness = new();

    [Fact]
    public async Task CreateTokenAsync_RecordsWhoTheTokenIsForAndHowLongItLasts()
    {
        // Arrange
        string subject = Generated.NewUserId().ToString(),
            tokenId = Generated.NewClientIdentifier();
        var token = NewToken(subject);

        // Act
        await CreateAsync(token, JwtCarrying(new Claim(JwtClaimTypes.JwtId, tokenId)));

        // Assert
        var span = Assert.Single(_harness.StoppedActivities);
        Assert.Equal(AuditedTokenCreation.ActivityName, span.OperationName);
        Assert.Equal(subject, span.GetTagItem(PrivilegedPageAudit.UserTagName));
        Assert.Equal(token.ClientId, span.GetTagItem(AuditedTokenCreation.ClientTagName));
        Assert.Equal(tokenId, span.GetTagItem(AuditedTokenCreation.TokenTagName));
        Assert.Equal(token.Type, span.GetTagItem(AuditedTokenCreation.TokenTypeTagName));
        Assert.Equal(token.Scopes, span.GetTagItem(AuditedTokenCreation.ScopesTagName));
        Assert.Equal(token.Lifetime, span.GetTagItem(AuditedTokenCreation.LifetimeTagName));
    }

    [Fact]
    public async Task CreateTokenAsync_ReturnsTheTokenUnchangedAndNeverRecordsIt()
    {
        // Arrange
        var jwt = JwtCarrying(new Claim(JwtClaimTypes.JwtId, Generated.NewClientIdentifier()));

        // Act
        var created = await CreateAsync(NewToken(Generated.NewUserId().ToString()), jwt);

        // Assert
        Assert.Equal(jwt, created);
        Assert.DoesNotContain(jwt, Assert.Single(_harness.StoppedActivities).TagObjects.Select(tag => tag.Value));
    }

    [Fact]
    public async Task CreateTokenAsync_ATokenWithNoId_RecordsNoId()
    {
        // Arrange
        var jwt = JwtCarrying(new Claim(JwtClaimTypes.Subject, Generated.NewUserId().ToString()));

        // Act
        await CreateAsync(NewToken(Generated.NewUserId().ToString()), jwt);

        // Assert
        Assert.Null(Assert.Single(_harness.StoppedActivities).GetTagItem(AuditedTokenCreation.TokenTagName));
    }

    [Fact]
    public async Task CreateTokenAsync_NullToken_Throws()
    {
        // Arrange
        var creation = new AuditedTokenCreation(Mock.Of<ITokenCreationService>(MockBehavior.Strict), _harness.Telemetry);

        // Act
        var result = await MethodGuard.InvokeAsync(
            typeof(AuditedTokenCreation),
            nameof(AuditedTokenCreation.CreateTokenAsync),
            creation,
            [null, TestContext.Current.CancellationToken]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    public void Dispose() => _harness.Dispose();

    private static string JwtCarrying(Claim claim) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor { Subject = new ClaimsIdentity([claim]) });

    private static Token NewToken(string subject) => new()
    {
        ClientId = Generated.NewClientIdentifier(),
        Lifetime = Generated.NewExpiresInSeconds(),
        Claims =
        [
            new Claim(JwtClaimTypes.Subject, subject),
            new Claim(JwtClaimTypes.Scope, Generated.NewClientIdentifier())
        ],
    };

    private async Task<string> CreateAsync(Token token, string jwt)
    {
        var inner = new Mock<ITokenCreationService>(MockBehavior.Strict);
        inner.Setup(service => service.CreateTokenAsync(token, TestContext.Current.CancellationToken)).ReturnsAsync(jwt);
        return await new AuditedTokenCreation(inner.Object, _harness.Telemetry).CreateTokenAsync(token, TestContext.Current.CancellationToken);
    }
}
