namespace Identity.Tests.Unit.Pages.Admin.Clients;

using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.Clients;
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
    public async Task OnPostAsync_ReturnsPage_WhenModelInvalid()
    {
        // Arrange
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        var model = new Create(ctx.Object);
        model.ModelState.AddModelError(nameof(Client.ClientId), Generated.NewValidationMessage());

        // Act
        var result = await model.OnPostAsync();

        // Assert
        Assert.IsType<PageResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_AddsAndRedirects_WhenValid()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<Client>());
        mockSet.Setup(s => s.Add(It.IsAny<Client>())).Returns(MockDbSetHelper.DetachedEntry<Client>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.Clients).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var client = new Client { ClientId = Generated.NewClientIdentifier() };
        var model = new Create(ctx.Object) { Client = client };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        mockSet.Verify(s => s.Add(client), Times.Once);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingDetailsIndex, redirect.PageName);
    }
}
