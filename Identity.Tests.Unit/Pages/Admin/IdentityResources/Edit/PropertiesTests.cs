namespace Identity.Tests.Unit.Pages.Admin.IdentityResources.Edit;

using Duende.IdentityServer;
using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.IdentityResources.Edit;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class PropertiesTests
{
    private static readonly string PropertyKey = Generated.NewPropertyKey();

    private static readonly string PropertyValue = Generated.NewPropertyValue();

    private static readonly int ExistingEntityId = Generated.NewEntityId();
    private static readonly int MissingEntityId = ExistingEntityId + 1;

    [Fact]
    public async Task OnGetAsync_ReturnsPage_WhenFound()
    {
        // Arrange
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId, Properties = [new IdentityResourceProperty { Key = PropertyKey, Value = PropertyValue }] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object);

        // Act
        var result = await model.OnGetAsync(ExistingEntityId);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Single(model.Resources);
    }

    [Fact]
    public async Task OnGetAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<IdentityResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object);

        // Act
        var result = await model.OnGetAsync(MissingEntityId);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_AddsNewProperty()
    {
        // Arrange
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId, Properties = [] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Properties(ctx.Object)
        {
            Resources = [new IdentityResourceProperty { Id = 0, Key = PropertyKey, Value = PropertyValue }],
        };

        // Act
        var result = await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Equal(PropertyKey, onlyProperty.Key);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(Properties.DetailsPageName, redirect.PageName);
    }

    [Fact]
    public async Task OnPostAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<IdentityResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        var result = await model.OnPostAsync(MissingEntityId);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_RemovesAbsentProperty()
    {
        // Arrange
        var existing = new IdentityResourceProperty { Id = ExistingEntityId, Key = PropertyKey, Value = PropertyValue, IdentityResourceId = ExistingEntityId };
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId, Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        await model.OnPostAsync(ExistingEntityId);

        // Assert
        Assert.Empty(resource.Properties);
    }

    [Fact]
    public async Task OnPostAsync_ExistingPropertyPosted_UpdatesItsKeyAndValueAndSaves()
    {
        // Arrange
        var existing = new IdentityResourceProperty { Id = ExistingEntityId, Key = PropertyKey, Value = PropertyValue, IdentityResourceId = ExistingEntityId };
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId, Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var postedKey = Generated.NewPropertyKey();
        var postedValue = Generated.NewPropertyValue();
        var model = new Properties(ctx.Object) { Resources = [new IdentityResourceProperty { Id = ExistingEntityId, Key = postedKey, Value = postedValue }] };

        // Act
        await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Same(existing, onlyProperty);
        Assert.Equal(postedKey, onlyProperty.Key);
        Assert.Equal(postedValue, onlyProperty.Value);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task OnPostAsync_PostedPropertyMatchingNothingPersisted_ChangesNothing()
    {
        // Arrange
        var existing = new IdentityResourceProperty { Id = ExistingEntityId, Key = PropertyKey, Value = PropertyValue, IdentityResourceId = ExistingEntityId };
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId, Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var unmatchedKey = Generated.NewPropertyKey();
        var unmatchedValue = Generated.NewPropertyValue();
        var model = new Properties(ctx.Object)
        {
            Resources =
            [
                new IdentityResourceProperty { Id = ExistingEntityId, Key = PropertyKey, Value = PropertyValue },
                new IdentityResourceProperty { Id = MissingEntityId, Key = unmatchedKey, Value = unmatchedValue },
            ]
        };

        // Act
        await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Same(existing, onlyProperty);
        Assert.Equal(PropertyKey, onlyProperty.Key);
        Assert.Equal(PropertyValue, onlyProperty.Value);
    }

    [Fact]
    public async Task OnPostAddRowAsync_AddsBlankRow_WhenFound()
    {
        // Arrange
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        var result = await model.OnPostAddRowAsync(ExistingEntityId);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Single(model.Resources);
    }

    [Fact]
    public async Task OnPostAddRowAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<IdentityResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        var result = await model.OnPostAddRowAsync(MissingEntityId);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task OnPostRemoveRowAsync_RemovesRow_WhenValidIndex()
    {
        // Arrange
        var resource = new IdentityResource { Id = ExistingEntityId, Name = IdentityServerConstants.StandardScopes.OpenId };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [new IdentityResourceProperty { Id = ExistingEntityId, Key = PropertyKey, Value = PropertyValue }] };

        // Act
        var result = await model.OnPostRemoveRowAsync(ExistingEntityId, TestValues.FirstRowIndex);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Empty(model.Resources);
    }

    [Fact]
    public async Task OnPostRemoveRowAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<IdentityResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.IdentityResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        var result = await model.OnPostRemoveRowAsync(MissingEntityId, TestValues.FirstRowIndex);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }
}
