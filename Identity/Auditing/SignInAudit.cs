namespace Identity.Auditing;

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authentication.Cookies;

internal static class SignInAudit
{
    internal static Task RaiseSignedIn(CookieSignedInContext context)
    {
        var subject = context.Principal?.FindFirstValue(JwtClaimTypes.Subject);
        var method = context.Principal?.FindFirstValue(JwtClaimTypes.AuthenticationMethod);
        var events = context.HttpContext.RequestServices.GetRequiredService<IEventService>();
        return events.RaiseAsync(new UserLoginSuccessEvent(method, subject, subject, null), CancellationToken.None);
    }
}
