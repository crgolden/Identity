namespace Identity.RateLimiting;

public sealed record CallerRateLimitOptions(
    int RequestsPerMinute,
    int CredentialRequestsPerMinute);
