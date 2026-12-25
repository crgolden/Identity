namespace Identity.Logging;

using Serilog.Core;
using Serilog.Events;

internal static class LogEventExtensions
{
    internal static string? SourceContextOrNull(this LogEvent logEvent)
    {
        if (!logEvent.Properties.TryGetValue(Constants.SourceContextPropertyName, out var property)
            || property is not ScalarValue { Value: string sourceContext })
        {
            return null;
        }

        return sourceContext;
    }
}
