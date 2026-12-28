namespace Identity.Tests.Unit.Pages.Admin.SamlLogoutSessions;

using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.SamlLogoutSessions;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class DeleteTests
{
    private static readonly string SamlLogoutId = Generated.NewLogoutId();

    private static readonly int ExistingEntityId = Generated.NewEntityId();
    private static readonly int MissingEntityId = ExistingEntityId + 1;

    [Fact]
    public async Task OnGetAsync_ReturnsPage_WhenFound()
    {
        // Arrange
        var session = new SamlLogoutSession { Id = ExistingEntityId, LogoutId = SamlLogoutId };
        var mockSet = MockDbSetHelper.BuildMockDbSet([session]);
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.SamlLogoutSessions).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnGetAsync(ExistingEntityId);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Equal(SamlLogoutId, model.SamlLogoutSession.LogoutId);
    }

    [Fact]
    public async Task OnGetAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<SamlLogoutSession>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.SamlLogoutSessions).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnGetAsync(MissingEntityId);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_Deletes_WhenFound()
    {
        // Arrange
        var session = new SamlLogoutSession { Id = ExistingEntityId };
        var mockSet = MockDbSetHelper.BuildMockDbSet([session]);
        mockSet.Setup(s => s.Remove(session)).Returns(MockDbSetHelper.DetachedEntry<SamlLogoutSession>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.SamlLogoutSessions).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnPostAsync(ExistingEntityId);

        // Assert
        ctx.Verify(c => c.SamlLogoutSessions.Remove(session), Times.Once);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingIndex, redirect.PageName);
    }

    [Fact]
    public async Task OnPostAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<SamlLogoutSession>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.SamlLogoutSessions).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnPostAsync(MissingEntityId);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }
}
