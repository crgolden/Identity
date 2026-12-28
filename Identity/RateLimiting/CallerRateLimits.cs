namespace Identity.RateLimiting;

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Identity.Extensions;
using Microsoft.AspNetCore.RateLimiting;

public static class CallerRateLimits
{
    internal const string ProtocolPathPrefix = "/connect";

    internal const string UnknownCaller = "unknown";

    internal const string NotACredentialRequest = "not-a-credential-request";

    private const int NetworkPrefixBytes = 8;

    public static PartitionedRateLimiter<HttpContext> CreateGlobalLimiter(CallerRateLimitOptions options)
    {
        ThrowIfNull(options);
        return PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(context => PerCaller(context, options.RequestsPerMinute)),
            PartitionedRateLimiter.Create<HttpContext, string>(context => IsCredentialRequest(context.Request)
                ? PerCaller(context, options.CredentialRequestsPerMinute)
                : RateLimitPartition.GetNoLimiter(NotACredentialRequest)));
    }

    public static RateLimitPartition<string> PerCaller(HttpContext context, int permitLimit)
    {
        ThrowIfNull(context);
        return RateLimitPartition.GetFixedWindowLimiter(
            CallerOf(context.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(HostingConstants.RateLimiterWindowMinutes),
                QueueLimit = 0,
            });
    }

    public static ValueTask TellCallerWhenToRetry(OnRejectedContext context, CancellationToken cancellationToken)
    {
        ThrowIfNull(context);
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter =
                ((long)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        return ValueTask.CompletedTask;
    }

    internal static string CallerOf(IPAddress? address)
    {
        if (address is null)
        {
            return UnknownCaller;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? System.Convert.ToHexString(address.GetAddressBytes().AsSpan(0, NetworkPrefixBytes))
            : address.ToString();
    }

    internal static bool IsCredentialRequest(HttpRequest request) =>
        request.Path.StartsWithSegments(ProtocolPathPrefix, StringComparison.OrdinalIgnoreCase)
        || (HttpMethods.IsPost(request.Method)
            && request.Path.StartsWithSegments(PasskeyEndpoints.AccountGroupPrefix, StringComparison.OrdinalIgnoreCase));
}
