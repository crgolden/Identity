namespace Identity.Tests.Unit.Pages.Admin.PersistedGrants;

using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.PersistedGrants;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class DeleteTests
{
    private static readonly string GrantSubjectId = Generated.NewSubjectId();

    private static readonly string ExistingKey = Generated.NewUserId().ToString();
    private static readonly string MissingKey = Generated.NewUserId().ToString();

    [Fact]
    public async Task OnGetAsync_ReturnsPage_WhenFound()
    {
        // Arrange
        var grant = new PersistedGrant { Key = ExistingKey, SubjectId = GrantSubjectId };
        var mockSet = MockDbSetHelper.BuildMockDbSet([grant]);
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.PersistedGrants).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnGetAsync(ExistingKey);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Equal(GrantSubjectId, model.PersistedGrant.SubjectId);
    }

    [Fact]
    public async Task OnGetAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<PersistedGrant>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.PersistedGrants).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnGetAsync(MissingKey);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_Deletes_WhenFound()
    {
        // Arrange
        var grant = new PersistedGrant { Key = ExistingKey };
        var mockSet = MockDbSetHelper.BuildMockDbSet([grant]);
        mockSet.Setup(s => s.Remove(grant)).Returns(MockDbSetHelper.DetachedEntry<PersistedGrant>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.PersistedGrants).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnPostAsync(ExistingKey);

        // Assert
        ctx.Verify(c => c.PersistedGrants.Remove(grant), Times.Once);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingIndex, redirect.PageName);
    }

    [Fact]
    public async Task OnPostAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<PersistedGrant>());
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.PersistedGrants).Returns(mockSet.Object);
        var model = new Delete(ctx.Object);

        // Act
        var result = await model.OnPostAsync(MissingKey);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }
}
