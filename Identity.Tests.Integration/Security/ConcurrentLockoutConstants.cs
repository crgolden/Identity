namespace Identity.Tests.Integration.Security;

internal static class ConcurrentLockoutConstants
{
    internal const int FewestAttemptsPerThreshold = 2;
    internal const int MostAttemptsPerThreshold = 3;
}
