namespace Identity.Tests.Unit.Logging;

using global::Identity.Logging;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class DuendeLicenseNoticeTests
{
    [Fact]
    public void IsNoLicenseConfiguredNotice_DropsTheUnlicensedNotice()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseNotice.NoValidLicenseKeyEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Error);

        // Assert
        Assert.Empty(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_DropsTheUnlicensedFeatureWarningThatNamesPar()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseNotice.FeatureUsedNoLicenseEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Warning);

        // Assert
        Assert.Empty(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_DropsTheUnlicensedEntitlementCountWarning()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseNotice.QuantizedNoLicenseEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Warning);

        // Assert
        Assert.Empty(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsTheMalformedLicenseKeyEventFromTheSameSource()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.ErrorValidatingV2LicenseKeyEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Critical);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsTheExpiredLicenseEventFromTheSameSource()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.LicenseExpiredEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Error);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsAFeatureMissingFromAConfiguredLicense()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.FeatureNotLicensedEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Warning);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsAnEntitlementBeyondItsLicensedLimit()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.QuantizedExceedsLimitEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Warning);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsTheLicenseValidUntilNotice()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.LicenseValidUntilEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Information);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsTheValidLicenseNotice()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.LicenseValidEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Information);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsAnEntitlementBeyondItsLicensedGrace()
    {
        // Arrange
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseEventConstants.QuantizedExceedsGraceEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Error);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsADroppedEventNameWhenItComesFromAnotherSource()
    {
        // Arrange
        var sourceContext = $"Contoso.Licensing.{Guid.NewGuid():N}";
        var eventId = new EventId(Generated.NewEntityId(), DuendeLicenseNotice.NoValidLicenseKeyEventName);

        // Act
        var reachedTheSink = WriteThroughFilter(sourceContext, eventId, LogLevel.Error);

        // Assert
        Assert.Single(reachedTheSink);
    }

    [Fact]
    public void IsNoLicenseConfiguredNotice_KeepsAnotherEventCarryingADroppedEventIdentifier()
    {
        // Arrange
        var eventId = new EventId(DuendeLicenseEventConstants.NoValidLicenseKeyEventId, $"Event{Guid.NewGuid():N}");

        // Act
        var reachedTheSink = WriteThroughFilter(DuendeLicenseNotice.LicenseValidatorSourceContext, eventId, LogLevel.Error);

        // Assert
        Assert.Single(reachedTheSink);
    }

    private static IReadOnlyList<LogEvent> WriteThroughFilter(string sourceContext, EventId eventId, LogLevel logLevel)
    {
        var sink = new CapturingSink();
        var notice = Generated.NewValidationMessage();
        using (var loggerFactory = LoggerFactory.Create(loggingBuilder => loggingBuilder
                   .SetMinimumLevel(LogLevel.Trace)
                   .AddSerilog(
                       new LoggerConfiguration()
                           .MinimumLevel.Verbose()
                           .Filter.ByExcluding(DuendeLicenseNotice.IsNoLicenseConfiguredNotice)
                           .WriteTo.Sink(sink)
                           .CreateLogger(),
                       dispose: true)))
        {
            loggerFactory
                .CreateLogger(sourceContext)
                .Log(logLevel, eventId, notice, exception: null, static (state, _) => state);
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
