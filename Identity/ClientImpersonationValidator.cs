namespace Identity;

using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Validation;

public sealed class ClientImpersonationValidator(IdentityServerOptions options) : DefaultClientConfigurationValidator(options)
{
    internal const string ClaimsWithoutThePrefixMessage = "A client that carries claims must keep the default client claims prefix.";

    private static readonly string? RequiredPrefix = new Client().ClientClaimsPrefix;

    protected override Task ValidatePropertiesAsync(ClientConfigurationValidationContext context)
    {
        if (context.IsValid
            && context.Client.Claims.Count > 0
            && !string.Equals(context.Client.ClientClaimsPrefix, RequiredPrefix, StringComparison.Ordinal))
        {
            context.SetError(ClaimsWithoutThePrefixMessage);
        }

        return Task.CompletedTask;
    }
}
