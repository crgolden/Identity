namespace Identity.Auditing;

using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Mvc.Filters;

public sealed class PrivilegedPageAudit : IAsyncPageFilter
{
    internal const string ActivityName = "identity.privileged_page";

    internal const string UserTagName = "enduser.id";

    internal const string ClientAddressTagName = "client.address";

    internal const string HandlerTagName = "identity.handler";

    internal const string RouteValueTagPrefix = "identity.route.";

    private readonly IEventService _events;

    private readonly Telemetry _telemetry;

    public PrivilegedPageAudit(IEventService events, Telemetry telemetry)
    {
        ThrowIfNull(events);
        ThrowIfNull(telemetry);
        _events = events;
        _telemetry = telemetry;
    }

    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        ThrowIfNull(context);
        ThrowIfNull(next);
        var request = context.HttpContext.Request;
        var page = context.ActionDescriptor.ViewEnginePath;
        var address = context.HttpContext.Connection.RemoteIpAddress?.ToString();
        var subject = context.HttpContext.User.FindFirstValue(JwtClaimTypes.Subject);
        using var activity = _telemetry.StartActivity(ActivityName);
        activity?.SetTag(UserTagName, subject);
        activity?.SetTag(ClientAddressTagName, address);
        activity?.SetTag(Telemetry.Metrics.PageTagName, page);
        activity?.SetTag(Telemetry.Metrics.MethodTagName, request.Method);
        activity?.SetTag(HandlerTagName, context.HandlerMethod?.Name);
        foreach (var (key, value) in context.RouteData.Values)
        {
            activity?.SetTag(RouteValueTagPrefix + key, value);
        }

        var executed = await next();
        var succeeded = executed.Exception is null && context.ModelState.IsValid;
        activity?.SetTag(Telemetry.Metrics.SucceededTagName, succeeded);
        if (IsAdminPage(page))
        {
            _telemetry.AdminRequest(page, request.Method, address, succeeded, request.Headers.UserAgent);
        }
        else
        {
            _telemetry.AccountRequest(page, request.Method, succeeded);
        }

        var privilegedPageEvent = new PrivilegedPageEvent(succeeded)
        {
            SubjectId = subject,
            Page = page,
            Method = request.Method,
            Handler = context.HandlerMethod?.Name,
            RouteValues = context.RouteData.Values.ToDictionary(x => x.Key, x => x.Value?.ToString(), StringComparer.OrdinalIgnoreCase),
        };
        await _events.RaiseAsync(privilegedPageEvent, CancellationToken.None);
    }

    private static bool IsAdminPage(string page) =>
        page.StartsWith(AuthorizationNames.AdminFolder + '/', StringComparison.OrdinalIgnoreCase);
}
