namespace Identity.Tests.Unit.Logging;

using Duende.IdentityServer.Configuration;
using Duende.IdentityServer.Events;
using Duende.IdentityServer.Services;
using global::Identity.Auditing;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Core;
using Serilog.Events;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class SecurityEventLogTests
{
    [Fact]
    public async Task ASecurityEvent_ReachesTheLogWhenTheDefaultLevelIsWarning()
    {
        // Arrange
        var subject = Generated.NewUserId().ToString();
        var securityEvent = new PrivilegedPageEvent(succeeded: true)
        {
            SubjectId = subject,
            Page = Generated.NewLocalPath(),
            Method = HttpMethods.Post,
            RouteValues = new Dictionary<string, string?>(StringComparer.Ordinal),
        };
        var sink = new CapturingSink();
        await using var services = NewServices(sink);

        // Act
        await services.GetRequiredService<IEventService>().RaiseAsync(securityEvent, TestContext.Current.CancellationToken);

        // Assert
        Assert.Contains(subject, Assert.Single(sink.Events).RenderMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnyOtherInformation_StaysOutOfTheLogWhenTheDefaultLevelIsWarning()
    {
        // Arrange
        using var logger = NewLogger(new CapturingSink());

        // Act
        var enabled = logger.ForContext<SecurityEventLogTests>().IsEnabled(LogEventLevel.Information);

        // Assert
        Assert.False(enabled);
    }

    private static Logger NewLogger(CapturingSink sink)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile(SecurityEventLogConstants.SettingsFileName)
            .AddInMemoryCollection([new(SecurityEventLogConstants.DefaultLevelKey, nameof(LogEventLevel.Warning))])
            .Build();
        return new LoggerConfiguration().ReadFrom.Configuration(configuration).WriteTo.Sink(sink).CreateLogger();
    }

    private static ServiceProvider NewServices(CapturingSink sink)
    {
        var options = new IdentityServerOptions();
        options.Events.RaiseSuccessEvents = true;
        return new ServiceCollection()
            .AddLogging(loggingBuilder => loggingBuilder.AddSerilog(NewLogger(sink), dispose: true))
            .AddSingleton(options)
            .AddSingleton(TimeProvider.System)
            .AddHttpContextAccessor()
            .AddTransient<IEventSink, DefaultEventSink>()
            .AddTransient<IEventService, DefaultEventService>()
            .BuildServiceProvider();
    }

    private sealed class CapturingSink : ILogEventSink
    {
        private readonly List<LogEvent> _events = [];

        public IReadOnlyList<LogEvent> Events => _events;

        public void Emit(LogEvent logEvent) => _events.Add(logEvent);
    }
}
