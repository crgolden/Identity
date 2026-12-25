namespace Identity.Tests.Unit.Logging;

using System.Text;
using Duende.IdentityServer.Configuration;
using global::Identity.Logging;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.Extensions.Logging;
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
        var reachedTheSink = WriteThroughFilter(sourceContext, LogRequestValidationNotice);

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
        var reachedTheSink = WriteThroughFilter(sourceContext, logger => logger.Log(LogLevel.Error, "{Message}", otherMessage));

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsRequestValidationNotice_KeepsTheSameMessageFromAnotherSource()
    {
        // Arrange
        var otherSourceContext = Generated.NewToken();

        // Act
        var reachedTheSink = WriteThroughFilter(otherSourceContext, LogRequestValidationNotice);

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
    public void TheShippedIdentityServerAssembly_StillLogsTheDroppedMessage()
    {
        // Arrange
        var identityServer = typeof(IdentityServerOptions).Assembly;
        var messageBytes = Encoding.Unicode.GetBytes(DuendeAuthorizeNotice.RequestValidationFailedMessage);

        // Act
        var position = File.ReadAllBytes(identityServer.Location).AsSpan().IndexOf(messageBytes);

        // Assert
        Assert.True(position >= 0, $"{identityServer.Location} no longer carries the message the authorize-notice filter drops.");
    }

    private static void LogRequestValidationNotice(Microsoft.Extensions.Logging.ILogger logger) =>
        logger.Log(LogLevel.Error, DuendeAuthorizeNotice.RequestValidationFailedMessage);

    private static IReadOnlyList<LogEvent> WriteThroughFilter(string sourceContext, Action<Microsoft.Extensions.Logging.ILogger> write)
    {
        var sink = new CapturingSink();
        using (var loggerFactory = LoggerFactory.Create(loggingBuilder => loggingBuilder
                   .AddSerilog(
                       new LoggerConfiguration()
                           .Filter.ByExcluding(DuendeAuthorizeNotice.IsRequestValidationNotice)
                           .WriteTo.Sink(sink)
                           .CreateLogger(),
                       dispose: true)))
        {
            write(loggerFactory.CreateLogger(sourceContext));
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
