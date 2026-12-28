namespace Identity.Tests.Unit.Logging;

using System.Collections.Specialized;
using System.Reflection;
using System.Security.Claims;
using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Hosting;
using Duende.IdentityServer.ResponseHandling;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Duende.IdentityServer.Validation;
using global::Identity.Logging;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Serilog;
using Serilog.Core;
using Serilog.Events;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class DuendeAuthorizeNoticeTests
{
    public static TheoryData<string> AuthorizeSourceContexts => new(
        DuendeAuthorizeNotice.AuthorizeEndpointSourceContext,
        DuendeAuthorizeNotice.AuthorizeCallbackEndpointSourceContext);

    [Theory]
    [MemberData(nameof(AuthorizeSourceContexts))]
    public void IsRequestValidationNotice_DropsTheNoticeFromEachAuthorizeEndpoint(string sourceContext)
    {
        // Act
        var reachedTheSink = LogThroughFilter(sourceContext, DuendeAuthorizeNotice.RequestValidationFailedMessage);

        // Assert
        Assert.Empty(reachedTheSink);
    }

    [Theory]
    [MemberData(nameof(AuthorizeSourceContexts))]
    public void IsRequestValidationNotice_KeepsEveryOtherErrorFromTheSameEndpoint(string sourceContext)
    {
        // Arrange
        var otherMessage = Generated.NewValidationMessage();

        // Act
        var reachedTheSink = LogThroughFilter(sourceContext, otherMessage);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsRequestValidationNotice_KeepsTheSameMessageFromAnotherSource()
    {
        // Arrange
        var otherSourceContext = Generated.NewToken();

        // Act
        var reachedTheSink = LogThroughFilter(otherSourceContext, DuendeAuthorizeNotice.RequestValidationFailedMessage);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Theory]
    [MemberData(nameof(AuthorizeSourceContexts))]
    public void TheShippedIdentityServerAssembly_StillDefinesEachFilteredEndpoint(string sourceContext)
    {
        // Arrange
        var identityServer = typeof(IdentityServerOptions).Assembly;

        // Act
        var endpoint = identityServer.GetType(sourceContext, throwOnError: false);

        // Assert
        Assert.NotNull(endpoint);
    }

    [Fact]
    public async Task TheShippedAuthorizeEndpoint_LogsTheDroppedNoticeWhenItRefusesARequest()
    {
        // Arrange
        var refusal = new AuthorizeRequestValidationResult(
            new ValidatedAuthorizeRequest { Raw = [] },
            Generated.NewToken(),
            Generated.NewToken());
        var validator = new Mock<IAuthorizeRequestValidator>();
        validator
            .Setup(x => x.ValidateAsync(It.IsAny<NameValueCollection>(), It.IsAny<CancellationToken>(), It.IsAny<ClaimsPrincipal?>()))
            .ReturnsAsync(refusal);
        var sink = new CapturingSink();
        await using var services = new ServiceCollection()
            .AddLogging(loggingBuilder => loggingBuilder
                .AddSerilog(new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger(), dispose: true))
            .AddSingleton(new IdentityServerOptions())
            .AddSingleton(validator.Object)
            .AddSingleton(Mock.Of<IEventService>())
            .AddSingleton(Mock.Of<IUserSession>())
            .AddSingleton(Mock.Of<IConsentMessageStore>())
            .AddSingleton(Mock.Of<IAuthorizeInteractionResponseGenerator>())
            .AddSingleton(Mock.Of<IAuthorizeResponseGenerator>())
            .BuildServiceProvider();
        var endpointType = typeof(IdentityServerOptions).Assembly
            .GetType(DuendeAuthorizeNotice.AuthorizeEndpointSourceContext, throwOnError: true);
        Assert.NotNull(endpointType);
        var endpoint = Assert.IsType<IEndpointHandler>(
            ActivatorUtilities.CreateInstance(services, endpointType),
            exactMatch: false);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Get;

        // Act
        await endpoint.ProcessAsync(httpContext);

        // Assert
        Assert.Single(sink.Events, DuendeAuthorizeNotice.IsRequestValidationNotice);
    }

    private static IReadOnlyList<LogEvent> LogThroughFilter(string sourceContext, string message)
    {
        var endpointError = typeof(IdentityServerOptions).Assembly
            .GetType(DuendeEndpointLogConstants.LogTypeName, throwOnError: true)?
            .GetMethod(DuendeEndpointLogConstants.EndpointErrorMethodName, BindingFlags.Static | BindingFlags.NonPublic);
        Assert.NotNull(endpointError);

        var sink = new CapturingSink();
        using (var loggerFactory = LoggerFactory.Create(loggingBuilder => loggingBuilder
                   .AddSerilog(
                       new LoggerConfiguration()
                           .Filter.ByExcluding(DuendeAuthorizeNotice.IsRequestValidationNotice)
                           .WriteTo.Sink(sink)
                           .CreateLogger(),
                       dispose: true)))
        {
            endpointError.Invoke(null, [loggerFactory.CreateLogger(sourceContext), message]);
        }

        return sink.Events;
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<LogEvent> _events = [];

        public IReadOnlyList<LogEvent> Events => _events;

        public void Emit(LogEvent logEvent) => _events.Add(logEvent);
    }
}
