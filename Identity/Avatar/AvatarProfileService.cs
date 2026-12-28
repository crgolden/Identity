namespace Identity.Avatar;

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.AspNetIdentity;
using Duende.IdentityServer.Models;
using Microsoft.AspNetCore.Identity;

public class AvatarProfileService : ProfileService<IdentityUser<Guid>>
{
    private readonly IAvatarService _avatarService;

    public AvatarProfileService(
        UserManager<IdentityUser<Guid>> userManager,
        IUserClaimsPrincipalFactory<IdentityUser<Guid>> claimsFactory,
        IAvatarService avatarService)
        : base(userManager, claimsFactory)
    {
        ThrowIfNull(avatarService);
        _avatarService = avatarService;
    }

    protected override async Task GetProfileDataAsync(ProfileDataRequestContext context, IdentityUser<Guid> user)
    {
        var principal = await GetUserClaimsAsync(user);
        var claims = principal.Claims.ToList();

        var pictureRequested = context.RequestedClaimTypes.Contains(JwtClaimTypes.Picture, StringComparer.Ordinal);
        var storedPicture = claims.Find(
            claim => string.Equals(claim.Type, JwtClaimTypes.Picture, StringComparison.Ordinal)
                && !_avatarService.IsOwnComputedUrl(claim.Value));

        if (pictureRequested && storedPicture is null && (user.Email ?? user.UserName) is { Length: > 0 } identifier)
        {
            claims.RemoveAll(
                claim => string.Equals(claim.Type, JwtClaimTypes.Picture, StringComparison.Ordinal));

            var avatarUrl = await _avatarService.GetAvatarUrlAsync(identifier);
            if (avatarUrl is not null)
            {
                claims.Add(new Claim(JwtClaimTypes.Picture, avatarUrl.AbsoluteUri));
            }
        }

        context.AddRequestedClaims(claims);
    }
}
