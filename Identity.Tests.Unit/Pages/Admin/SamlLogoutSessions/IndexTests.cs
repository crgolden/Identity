namespace Identity.Tests.Unit.Pages.Admin.SamlLogoutSessions;

using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.SamlLogoutSessions;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class IndexTests
{
    [Fact]
    public void IsPageModel()
    {
        // Arrange
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);

        // Act
        var model = new Index(ctx.Object);

        // Assert
        Assert.IsType<PageModel>(model, exactMatch: false);
    }

    [Fact]
    public void Constructor_StartsWithNoSamlLogoutSessions()
    {
        // Arrange
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);

        // Act
        var model = new Index(ctx.Object);

        // Assert
        Assert.Empty(model.SamlLogoutSessions);
    }

    [Fact]
    public async Task OnGetAsync_ReturnsSortedDescending()
    {
        // Arrange
        var expiringEarlier = Generated.NewUtcDateTime();
        var expiringLaterId = Generated.NewEntityId();
        var data = new[]
        {
            new SamlLogoutSession { Id = Generated.NewEntityId(), ExpiresAtUtc = expiringEarlier },
            new SamlLogoutSession { Id = expiringLaterId, ExpiresAtUtc = expiringEarlier.AddDays(TestValues.DaysBetweenExpiries) },
        };
        var mockSet = MockDbSetHelper.BuildMockDbSet(data);
        var ctx = new Mock<IPersistedGrantDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.SamlLogoutSessions).Returns(mockSet.Object);
        var model = new Index(ctx.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        Assert.Equal(data.Length, model.SamlLogoutSessions.Count);
        Assert.Equal(expiringLaterId, model.SamlLogoutSessions[0].Id);
    }
}
