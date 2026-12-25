namespace Identity.Tests.Integration;

using Google.Apis.Auth.AspNetCore3;
using Identity.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class GoogleCallbackTests(IntegrationFixture fixture)
{
    [Fact]
    public async Task GoogleCallback_WithNoSignInInProgress_IsLeftToTheRestOfThePipeline()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = HttpMethods.Get;
        context.Request.Path = CallbackPath(scope.ServiceProvider);
        var googleHandler = await RegisteredGoogleHandlerAsync(scope.ServiceProvider, context);

        var handled = await googleHandler.HandleRequestAsync();

        Assert.False(handled);
    }

    private static PathString CallbackPath(IServiceProvider services) =>
        services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(GoogleOpenIdConnectDefaults.AuthenticationScheme)
            .CallbackPath;

    private static async Task<IAuthenticationRequestHandler> RegisteredGoogleHandlerAsync(IServiceProvider services, HttpContext context)
    {
        var authenticationOptions = services.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        var googleScheme = authenticationOptions.SchemeMap[GoogleOpenIdConnectDefaults.AuthenticationScheme].Build();
        var googleHandler = Assert.IsType<IAuthenticationRequestHandler>(
            services.GetRequiredService(googleScheme.HandlerType),
            exactMatch: false);
        await googleHandler.InitializeAsync(googleScheme, context);
        return googleHandler;
    }
}
