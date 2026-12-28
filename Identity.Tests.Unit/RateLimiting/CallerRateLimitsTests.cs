namespace Identity.Tests.Unit.RateLimiting;

using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Identity.RateLimiting;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class CallerRateLimitsTests
{
    private const int OnePermit = 1;
    private const byte LowestBit = 1;
    private const long OneTick = 1;

    [Fact]
    public void GlobalLimiter_CallerOverTheRequestLimit_IsRefused()
    {
        // Arrange
        var caller = NewIPv4Address();
        using var limiter = CallerRateLimits.CreateGlobalLimiter(new CallerRateLimitOptions(OnePermit, OnePermit));
        using var first = limiter.AttemptAcquire(NewRequest(caller, HttpMethods.Get, Generated.NewLocalPath()));

        // Act
        using var second = limiter.AttemptAcquire(NewRequest(caller, HttpMethods.Get, Generated.NewLocalPath()));

        // Assert
        Assert.True(first.IsAcquired);
        Assert.False(second.IsAcquired);
    }

    [Fact]
    public void GlobalLimiter_OneCallerOverTheLimit_LeavesAnotherCallerServed()
    {
        // Arrange
        var flooding = NewIPv4Address();
        using var limiter = CallerRateLimits.CreateGlobalLimiter(new CallerRateLimitOptions(OnePermit, OnePermit));
        using var first = limiter.AttemptAcquire(NewRequest(flooding, HttpMethods.Get, Generated.NewLocalPath()));
        using var refused = limiter.AttemptAcquire(NewRequest(flooding, HttpMethods.Get, Generated.NewLocalPath()));

        // Act
        using var other = limiter.AttemptAcquire(NewRequest(AddressAfter(flooding), HttpMethods.Get, Generated.NewLocalPath()));

        // Assert
        Assert.False(refused.IsAcquired);
        Assert.True(other.IsAcquired);
    }

    [Fact]
    public void GlobalLimiter_CredentialRequestsOverTheirLimit_AreRefusedWhileOtherRequestsAreServed()
    {
        // Arrange
        var caller = NewIPv4Address();
        using var limiter = CallerRateLimits.CreateGlobalLimiter(new CallerRateLimitOptions(OnePermit + Generated.NewRequestQuota(), OnePermit));
        using var first = limiter.AttemptAcquire(NewRequest(caller, HttpMethods.Get, CallerRateLimits.ProtocolPathPrefix + Generated.NewLocalPath()));

        // Act
        using var second = limiter.AttemptAcquire(NewRequest(caller, HttpMethods.Get, CallerRateLimits.ProtocolPathPrefix + Generated.NewLocalPath()));
        using var page = limiter.AttemptAcquire(NewRequest(caller, HttpMethods.Get, Generated.NewLocalPath()));

        // Assert
        Assert.True(first.IsAcquired);
        Assert.False(second.IsAcquired);
        Assert.True(page.IsAcquired);
    }

    [Fact]
    public void IsCredentialRequest_PostUnderAccount_IsTrue()
    {
        // Arrange
        var context = NewRequest(NewIPv4Address(), HttpMethods.Post, PageRoutes.Login);

        // Act
        var result = CallerRateLimits.IsCredentialRequest(context.Request);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsCredentialRequest_GetUnderAccount_IsFalse()
    {
        // Arrange
        var context = NewRequest(NewIPv4Address(), HttpMethods.Get, PageRoutes.Login);

        // Act
        var result = CallerRateLimits.IsCredentialRequest(context.Request);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsCredentialRequest_PostOutsideAccountAndConnect_IsFalse()
    {
        // Arrange
        var context = NewRequest(NewIPv4Address(), HttpMethods.Post, AuthorizationNames.AdminFolder);

        // Act
        var result = CallerRateLimits.IsCredentialRequest(context.Request);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void CallerOf_TwoAddressesInOneIPv6Network_AreOneCaller()
    {
        // Arrange
        var network = Guid.NewGuid().ToByteArray();
        var neighbor = network.ToArray();
        neighbor[^1] ^= LowestBit;

        // Act
        var first = CallerRateLimits.CallerOf(new IPAddress(network));
        var second = CallerRateLimits.CallerOf(new IPAddress(neighbor));

        // Assert
        Assert.Equal(first, second);
    }

    [Fact]
    public void CallerOf_TwoIPv6Networks_AreTwoCallers()
    {
        // Arrange
        var network = Guid.NewGuid().ToByteArray();
        var otherNetwork = network.ToArray();
        otherNetwork[0] ^= LowestBit;

        // Act
        var first = CallerRateLimits.CallerOf(new IPAddress(network));
        var second = CallerRateLimits.CallerOf(new IPAddress(otherNetwork));

        // Assert
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void CallerOf_AnIPv4AddressMappedToIPv6_IsTheIPv4Caller()
    {
        // Arrange
        var address = NewIPv4Address();

        // Act
        var caller = CallerRateLimits.CallerOf(address.MapToIPv6());

        // Assert
        Assert.Equal(address.ToString(), caller);
    }

    [Fact]
    public void CallerOf_NoAddress_IsTheUnknownCaller()
    {
        // Act
        var caller = CallerRateLimits.CallerOf(null);

        // Assert
        Assert.Equal(CallerRateLimits.UnknownCaller, caller);
    }

    [Fact]
    public async Task CreateGlobalLimiter_NullOptions_Throws()
    {
        // Act
        var result = await MethodGuard.InvokeAsync(typeof(CallerRateLimits), nameof(CallerRateLimits.CreateGlobalLimiter), null, [null]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    [Fact]
    public async Task PerCaller_NullContext_Throws()
    {
        // Act
        var result = await MethodGuard.InvokeAsync(typeof(CallerRateLimits), nameof(CallerRateLimits.PerCaller), null, [null, OnePermit]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    [Fact]
    public async Task TellCallerWhenToRetry_NullContext_Throws()
    {
        // Act
        var result = await MethodGuard.InvokeAsync(
            typeof(CallerRateLimits),
            nameof(CallerRateLimits.TellCallerWhenToRetry),
            null,
            [null, TestContext.Current.CancellationToken]);

        // Assert
        Assert.Equal(result.ExpectedParamName, Assert.IsType<ArgumentNullException>(result.Thrown).ParamName);
    }

    [Fact]
    public async Task TellCallerWhenToRetry_TheLeaseNamesAWait_RoundsItUpToWholeSeconds()
    {
        // Arrange
        var seconds = Generated.NewExpiresInSeconds();
        object? wait = TimeSpan.FromSeconds(seconds) - TimeSpan.FromTicks(OneTick);
        var lease = new Mock<RateLimitLease>(MockBehavior.Strict);
        lease.Setup(x => x.TryGetMetadata(MetadataName.RetryAfter.Name, out wait)).Returns(true);
        var context = new OnRejectedContext { HttpContext = new DefaultHttpContext(), Lease = lease.Object };

        // Act
        await CallerRateLimits.TellCallerWhenToRetry(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(seconds.ToString(CultureInfo.InvariantCulture), context.HttpContext.Response.Headers.RetryAfter);
    }

    [Fact]
    public async Task TellCallerWhenToRetry_TheLeaseNamesNoWait_SendsNoHeader()
    {
        // Arrange
        object? wait = null;
        var lease = new Mock<RateLimitLease>(MockBehavior.Strict);
        lease.Setup(x => x.TryGetMetadata(MetadataName.RetryAfter.Name, out wait)).Returns(false);
        var context = new OnRejectedContext { HttpContext = new DefaultHttpContext(), Lease = lease.Object };

        // Act
        await CallerRateLimits.TellCallerWhenToRetry(context, TestContext.Current.CancellationToken);

        // Assert
        Assert.DoesNotContain(HeaderNames.RetryAfter, context.HttpContext.Response.Headers.Keys);
    }

    private static IPAddress NewIPv4Address() => new(Generated.NewIPv4AddressBytes());

    private static IPAddress AddressAfter(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        bytes[^1] ^= LowestBit;
        return new IPAddress(bytes);
    }

    private static DefaultHttpContext NewRequest(IPAddress caller, string method, string path)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = caller;
        context.Request.Method = method;
        context.Request.Path = path;
        return context;
    }
}
