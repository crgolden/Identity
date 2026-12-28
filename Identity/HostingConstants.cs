namespace Identity;

internal static class HostingConstants
{
    internal const string LogDataStreamType = "logs";

    internal const string LogDataStreamDataset = "app";

    internal const string UnversionedAssembly = "0.0.0";

    internal const string DeploymentEnvironmentAttribute = "deployment.environment";

    internal const string HostingMeterName = "Microsoft.AspNetCore.Hosting";

    internal const string RateLimitingMeterName = "Microsoft.AspNetCore.RateLimiting";

    internal const string AccountMeterName = "Microsoft.AspNetCore.Identity";

    internal const string DiagnosticsSummarySource = "Duende.IdentityServer.Diagnostics.Summary";

    internal const string DataProtectionKeysFolder = ".dataprotection-keys";

    internal const string TerminatedUnexpectedly = "Application terminated unexpectedly";

    internal const int RateLimiterWindowMinutes = 1;
}
