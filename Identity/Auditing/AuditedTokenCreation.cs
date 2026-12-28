namespace Identity.Auditing;

using Duende.IdentityModel;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Microsoft.IdentityModel.JsonWebTokens;

public sealed class AuditedTokenCreation : ITokenCreationService
{
    internal const string ActivityName = "identity.token_created";

    internal const string ClientTagName = "oauth.client.id";

    internal const string TokenTagName = "oauth.token.id";

    internal const string TokenTypeTagName = "oauth.token.type";

    internal const string ScopesTagName = "oauth.scopes";

    internal const string LifetimeTagName = "oauth.token.lifetime_seconds";

    private readonly ITokenCreationService _inner;

    private readonly Telemetry _telemetry;

    public AuditedTokenCreation(ITokenCreationService inner, Telemetry telemetry)
    {
        ThrowIfNull(inner);
        ThrowIfNull(telemetry);
        _inner = inner;
        _telemetry = telemetry;
    }

    public async Task<string> CreateTokenAsync(Token token, CancellationToken ct)
    {
        ThrowIfNull(token);
        using var activity = _telemetry.StartActivity(ActivityName);
        var created = await _inner.CreateTokenAsync(token, ct);
        activity?.SetTag(PrivilegedPageAudit.UserTagName, token.SubjectId);
        activity?.SetTag(ClientTagName, token.ClientId);
        activity?.SetTag(TokenTagName, TokenIdOf(created));
        activity?.SetTag(TokenTypeTagName, token.Type);
        activity?.SetTag(ScopesTagName, token.Scopes.ToArray());
        activity?.SetTag(LifetimeTagName, token.Lifetime);
        return created;
    }

    private static string? TokenIdOf(string created) =>
        new JsonWebToken(created).TryGetPayloadValue<string>(JwtClaimTypes.JwtId, out var tokenId) ? tokenId : null;
}
