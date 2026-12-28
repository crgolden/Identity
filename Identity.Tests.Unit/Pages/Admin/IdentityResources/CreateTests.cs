namespace Identity.Tests.Unit.Pages.Admin.IdentityResources;

using Duende.IdentityServer;
using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.IdentityResources;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class CreateTests
{
    [Fact]
    public void OnGet_ReturnsPage()
    {
        // Arrange
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        var model = new Create(ctx.Object);

        // Act
        var result = model.OnGet();

        // Assert
        Assert.IsType<PageResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_Redirects_WhenValid()
    {
        // Arrange
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources.Add(It.IsAny<IdentityResource>())).Returns(MockDbSetHelper.DetachedEntry<IdentityResource>());
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var resource = new IdentityResource { Name = IdentityServerConstants.StandardScopes.OpenId };
        var model = new Create(ctx.Object) { Resource = resource };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        ctx.Verify(c => c.IdentityResources.Add(resource), Times.Once);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingDetailsIndex, redirect.PageName);
    }

    [Fact]
    public async Task OnPostAsync_ReturnsPage_WhenInvalid()
    {
        // Arrange
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        var model = new Create(ctx.Object);
        model.ModelState.AddModelError(nameof(IdentityResource.Name), Generated.NewValidationMessage());

        // Act
        var result = await model.OnPostAsync();

        // Assert
        Assert.IsType<PageResult>(result);
    }
}
