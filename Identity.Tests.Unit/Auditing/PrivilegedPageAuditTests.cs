namespace Identity.Tests.Unit.Auditing;

using System.Net;
using System.Security.Claims;
using Duende.IdentityModel;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Services;
using Identity.Auditing;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.RazorPages.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class PrivilegedPageAuditTests : IDisposable
{
    private readonly TelemetryHarness _harness = new();

    private readonly List<Event> _raised = [];

    [Fact]
    public async Task AdminRequest_RecordsWhoFromWhereAndWhat()
    {
        // Arrange
        var subject = Generated.NewUserId().ToString();
        var routeKey = Generated.NewSchemeName();
        var routeValue = Generated.NewClientIdentifier();
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, subject);
        executing.RouteData.Values[routeKey] = routeValue;

        // Act
        await RunAsync(executing);

        // Assert
        var span = Assert.Single(_harness.StoppedActivities);
        Assert.Equal(subject, span.GetTagItem(PrivilegedPageAudit.UserTagName));
        Assert.Equal(executing.HttpContext.Connection.RemoteIpAddress?.ToString(), span.GetTagItem(PrivilegedPageAudit.ClientAddressTagName));
        Assert.Equal(executing.ActionDescriptor.ViewEnginePath, span.GetTagItem(Telemetry.Metrics.PageTagName));
        Assert.Equal(HttpMethods.Post, span.GetTagItem(Telemetry.Metrics.MethodTagName));
        Assert.Equal(routeValue, span.GetTagItem(PrivilegedPageAudit.RouteValueTagPrefix + routeKey));
        Assert.Equal(executing.HandlerMethod?.Name, span.GetTagItem(PrivilegedPageAudit.HandlerTagName));
        Assert.True(Assert.IsType<bool>(span.GetTagItem(Telemetry.Metrics.SucceededTagName)));
    }

    [Fact]
    public async Task PrivilegedRequest_RaisesAnEventNamingWhoDidWhat()
    {
        // Arrange
        var subject = Generated.NewUserId().ToString();
        var routeKey = Generated.NewSchemeName();
        var routeValue = Generated.NewClientIdentifier();
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, subject);
        executing.RouteData.Values[routeKey] = routeValue;

        // Act
        await RunAsync(executing);

        // Assert
        var raised = Assert.IsType<PrivilegedPageEvent>(Assert.Single(_raised));
        Assert.Equal(EventTypes.Success, raised.EventType);
        Assert.Equal(subject, raised.SubjectId);
        Assert.Equal(executing.ActionDescriptor.ViewEnginePath, raised.Page);
        Assert.Equal(HttpMethods.Post, raised.Method);
        Assert.Equal(executing.HandlerMethod?.Name, raised.Handler);
        Assert.Equal(routeValue, raised.RouteValues[routeKey]);
    }

    [Fact]
    public async Task PrivilegedRequest_TheHandlerThrew_RaisesAFailureEvent()
    {
        // Arrange
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, Generated.NewUserId().ToString());

        // Act
        await RunAsync(executing, new InvalidOperationException(Generated.NewFailureReason()));

        // Assert
        Assert.Equal(EventTypes.Failure, Assert.Single(_raised).EventType);
    }

    [Fact]
    public async Task AdminRequest_CountsThePageMethodAndAddress()
    {
        // Arrange
        Dictionary<string, object?> captured = [];
        using var listener = _harness.ListenTo(
            Telemetry.Metrics.AdminRequestCounterName,
            (_, tags) => captured = tags.ToDictionary(StringComparer.Ordinal));
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, Generated.NewUserId().ToString());

        // Act
        await RunAsync(executing);

        // Assert
        Assert.Equal(executing.ActionDescriptor.ViewEnginePath, captured[Telemetry.Metrics.PageTagName]);
        Assert.Equal(HttpMethods.Post, captured[Telemetry.Metrics.MethodTagName]);
        Assert.Equal(executing.HttpContext.Connection.RemoteIpAddress?.ToString(), captured[Telemetry.Metrics.ClientAddressTagName]);
        Assert.Equal(Telemetry.Metrics.TrueLabel, captured[Telemetry.Metrics.SucceededTagName]);
    }

    [Fact]
    public async Task AdminRequest_TheHandlerThrew_CountsAsNotSucceeded()
    {
        // Arrange
        Dictionary<string, object?> captured = [];
        using var listener = _harness.ListenTo(
            Telemetry.Metrics.AdminRequestCounterName,
            (_, tags) => captured = tags.ToDictionary(StringComparer.Ordinal));
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, Generated.NewUserId().ToString());

        // Act
        await RunAsync(executing, new InvalidOperationException(Generated.NewFailureReason()));

        // Assert
        Assert.Equal(Telemetry.Metrics.FalseLabel, captured[Telemetry.Metrics.SucceededTagName]);
    }

    [Fact]
    public async Task AdminRequest_TheFormWasInvalid_CountsAsNotSucceeded()
    {
        // Arrange
        Dictionary<string, object?> captured = [];
        using var listener = _harness.ListenTo(
            Telemetry.Metrics.AdminRequestCounterName,
            (_, tags) => captured = tags.ToDictionary(StringComparer.Ordinal));
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, Generated.NewUserId().ToString());
        executing.ModelState.AddModelError(Generated.NewSchemeName(), Generated.NewFailureReason());

        // Act
        await RunAsync(executing);

        // Assert
        Assert.Equal(Telemetry.Metrics.FalseLabel, captured[Telemetry.Metrics.SucceededTagName]);
    }

    [Fact]
    public async Task AccountRequest_CountsThePageWithoutTheAddress()
    {
        // Arrange
        Dictionary<string, object?> captured = [];
        using var listener = _harness.ListenTo(
            Telemetry.Metrics.AccountRequestCounterName,
            (_, tags) => captured = tags.ToDictionary(StringComparer.Ordinal));
        var page = AuthorizationNames.ManageFolder + Generated.NewLocalPath();
        var executing = NewExecutingContext(page, HttpMethods.Post, Generated.NewUserId().ToString());

        // Act
        await RunAsync(executing);

        // Assert
        Assert.Equal(page, captured[Telemetry.Metrics.PageTagName]);
        Assert.DoesNotContain(Telemetry.Metrics.ClientAddressTagName, captured.Keys);
    }

    [Fact]
    public async Task OnPageHandlerExecutionAsync_NullContext_Throws()
    {
        // Arrange
        var audit = new PrivilegedPageAudit(Mock.Of<IEventService>(MockBehavior.Strict), _harness.Telemetry);

        // Act
        var result = await MethodGuard.InvokeAsync(
            typeof(PrivilegedPageAudit),
            nameof(PrivilegedPageAudit.OnPageHandlerExecutionAsync),
            audit,
            [null, Mock.Of<PageHandlerExecutionDelegate>(MockBehavior.Strict)]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    [Fact]
    public async Task OnPageHandlerExecutionAsync_NullNext_Throws()
    {
        // Arrange
        var executing = NewExecutingContext(NewAdminPage(), HttpMethods.Post, Generated.NewUserId().ToString());
        var audit = new PrivilegedPageAudit(Mock.Of<IEventService>(MockBehavior.Strict), _harness.Telemetry);

        // Act
        var result = await MethodGuard.InvokeAsync(
            typeof(PrivilegedPageAudit),
            nameof(PrivilegedPageAudit.OnPageHandlerExecutionAsync),
            audit,
            [executing, null]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    public void Dispose() => _harness.Dispose();

    private static string NewAdminPage() => AuthorizationNames.AdminFolder + Generated.NewLocalPath();

    private static PageHandlerExecutingContext NewExecutingContext(string page, string method, string subject)
    {
        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(JwtClaimTypes.Subject, subject)], Generated.NewSchemeName())),
        };
        httpContext.Request.Method = method;
        httpContext.Connection.RemoteIpAddress = new IPAddress(Generated.NewIPv4AddressBytes());
        var pageContext = new PageContext(new ActionContext(httpContext, new RouteData(), new CompiledPageActionDescriptor { ViewEnginePath = page }));
        var handler = new HandlerMethodDescriptor { Name = Generated.NewSchemeName() };
        return new PageHandlerExecutingContext(pageContext, [], handler, new Dictionary<string, object?>(StringComparer.Ordinal), new object());
    }

    private async Task RunAsync(PageHandlerExecutingContext executing, Exception? thrown = null)
    {
        var executed = new PageHandlerExecutedContext(new PageContext(executing), [], null, new object()) { Exception = thrown };
        var events = new Mock<IEventService>(MockBehavior.Strict);
        events
            .Setup(x => x.RaiseAsync(It.IsAny<Event>(), It.IsAny<CancellationToken>()))
            .Callback<Event, CancellationToken>((raised, _) => _raised.Add(raised))
            .Returns(Task.CompletedTask);
        await new PrivilegedPageAudit(events.Object, _harness.Telemetry).OnPageHandlerExecutionAsync(executing, () => Task.FromResult(executed));
    }
}
