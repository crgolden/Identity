namespace Identity.Tests.Integration.Security;

using System.Net;
using Identity.Extensions;
using Identity.Tests.Integration.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

[Trait("Category", "Integration")]
[Collection(IntegrationCollection.Name)]
public sealed class AntiforgeryTests(IntegrationFixture fixture)
{
    [Theory]
    [InlineData(PageRoutes.Login)]
    [InlineData(PageRoutes.Register)]
    [InlineData(PageRoutes.ForgotPassword)]
    [InlineData(PageRoutes.ResendEmailConfirmation)]
    [InlineData(PageRoutes.Error)]
    public async Task Post_WithoutAntiforgeryToken_ReturnsBadRequest(string path)
    {
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var content = new FormUrlEncodedContent(Array.Empty<KeyValuePair<string, string>>());
        var response = await client.PostAsync(path, content, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PasskeyCreationOptions_Unauthenticated_DoesNotReturn200()
    {
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var response = await client.PostAsync(
            PasskeyEndpoints.CreationOptionsPath,
            content: null,
            TestContext.Current.CancellationToken);

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task PasskeyRequestOptions_WithoutAntiforgeryToken_ReturnsBadRequest()
    {
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var response = await client.PostAsync(
            $"{PasskeyEndpoints.RequestOptionsPath}?username={Uri.EscapeDataString(Generated.NewEmailAddress())}",
            content: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }
}
