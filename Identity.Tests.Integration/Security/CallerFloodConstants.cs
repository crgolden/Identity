namespace Identity.Tests.Integration.Security;

internal static class CallerFloodConstants
{
    internal const int LowestCredentialLimit = 10;

    internal const int HighestCredentialLimit = 60;

    internal const int RequestLimitMultiple = 5;

    internal const int FloodMultiple = 3;

    internal const int WindowsAFloodCanTouch = 2;

    internal const int ConcurrentRequests = 50;
}
