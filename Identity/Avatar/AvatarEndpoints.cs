namespace Identity.Avatar;

using Duende.IdentityModel;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;

public static class AvatarEndpoints
{
    internal const string RateLimiterPolicyName = "avatar";
    internal const int RateLimiterPermitLimit = 120;
    internal const string RoutePattern = "/avatar/{sub}";
    internal const string RedirectCacheControl = "public, max-age=300";
    internal const string EndpointName = "Avatar";

    public static IEndpointRouteBuilder MapAvatarEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapGet(RoutePattern, GetAvatarAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterPolicyName)
            .WithName(EndpointName);

        return endpoints;
    }

    internal static async Task<IResult> GetAvatarAsync(
        string sub,
        HttpContext httpContext,
        UserManager<IdentityUser<Guid>> userManager,
        IAvatarService avatarService,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(sub);
        if (user is null)
        {
            return Results.NotFound();
        }

        var claims = await userManager.GetClaimsAsync(user);
        var stored = claims.FirstOrDefault(
            x => string.Equals(x.Type, JwtClaimTypes.Picture, StringComparison.Ordinal)
                && !avatarService.IsOwnComputedUrl(x.Value));
        if (stored is not null
            && Uri.TryCreate(stored.Value, UriKind.Absolute, out var storedUrl)
            && string.Equals(storedUrl.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
        {
            httpContext.Response.Headers.CacheControl = RedirectCacheControl;
            return Results.Redirect(storedUrl.ToString());
        }

        var email = await userManager.GetEmailAsync(user) ?? await userManager.GetUserNameAsync(user);
        if (IsNullOrWhiteSpace(email))
        {
            return Results.NotFound();
        }

        var avatarUrl = await avatarService.GetAvatarUrlAsync(email, cancellationToken);
        if (avatarUrl is null)
        {
            return Results.NotFound();
        }

        httpContext.Response.Headers.CacheControl = RedirectCacheControl;
        return Results.Redirect(avatarUrl.ToString());
    }
}
