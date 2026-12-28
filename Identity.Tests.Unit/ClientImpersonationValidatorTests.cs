namespace Identity.Tests.Unit;

using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;
using Identity.Tests.Unit.Infrastructure;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class ClientImpersonationValidatorTests
{
    [Fact]
    public async Task ValidateAsync_ClaimsWithTheDefaultPrefix_IsValid()
    {
        // Arrange
        var client = NewClientWithClaim();

        // Act
        var context = await ValidateAsync(client);

        // Assert
        Assert.True(context.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_ClaimsWithNoPrefix_IsRefused()
    {
        // Arrange
        var client = NewClientWithClaim();
        client.ClientClaimsPrefix = null;

        // Act
        var context = await ValidateAsync(client);

        // Assert
        Assert.False(context.IsValid);
        Assert.Equal(ClientImpersonationValidator.ClaimsWithoutThePrefixMessage, context.ErrorMessage);
    }

    [Fact]
    public async Task ValidateAsync_ClaimsWithAnotherPrefix_IsRefused()
    {
        // Arrange
        var client = NewClientWithClaim();
        client.ClientClaimsPrefix = Generated.NewSchemeName();

        // Act
        var context = await ValidateAsync(client);

        // Assert
        Assert.False(context.IsValid);
    }

    [Fact]
    public async Task ValidateAsync_NoClaimsAndNoPrefix_IsValid()
    {
        // Arrange
        var client = NewClientWithClaim();
        client.Claims.Clear();
        client.ClientClaimsPrefix = null;

        // Act
        var context = await ValidateAsync(client);

        // Assert
        Assert.True(context.IsValid);
    }

    private static Client NewClientWithClaim() => new()
    {
        ClientId = Generated.NewClientIdentifier(),
        AllowedGrantTypes = GrantTypes.ClientCredentials,
        ClientSecrets = [new Secret(Generated.NewPassword())],
        Claims = [new ClientClaim(Generated.NewSchemeName(), Generated.NewDisplayName())],
    };

    private static async Task<ClientConfigurationValidationContext> ValidateAsync(Client client)
    {
        var context = new ClientConfigurationValidationContext(client);
        await new ClientImpersonationValidator(new IdentityServerOptions()).ValidateAsync(context, TestContext.Current.CancellationToken);
        return context;
    }
}
