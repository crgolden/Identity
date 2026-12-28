namespace Identity.Tests.Unit.Pages.Admin.ApiResources.Edit;

using Duende.IdentityServer.EntityFramework.Entities;
using Duende.IdentityServer.EntityFramework.Interfaces;
using Identity.Pages.Admin.ApiResources.Edit;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class PropertiesTests
{
    private static readonly string ExistingKey = Generated.NewPropertyKey();

    private static readonly string ExistingValue = Generated.NewPropertyValue();

    private static readonly string PostedKey = Generated.NewPropertyKey();

    private static readonly string PostedValue = Generated.NewPropertyValue();

    private static readonly string RemovedKey = Generated.NewPropertyKey();

    private static readonly string RemovedValue = Generated.NewPropertyValue();

    private static readonly int ExistingEntityId = Generated.NewEntityId();
    private static readonly int MissingEntityId = ExistingEntityId + 1;

    [Fact]
    public async Task OnGetAsync_ReturnsPage_WhenFound()
    {
        // Arrange
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName(), Properties = [new ApiResourceProperty { Id = ExistingEntityId, Key = ExistingKey, Value = ExistingValue }] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<ApiResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName(), Properties = [] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Properties(ctx.Object) { Resources = [new ApiResourceProperty { Id = 0, Key = PostedKey, Value = PostedValue }] };

        // Act
        var result = await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Equal(PostedKey, onlyProperty.Key);
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(Properties.DetailsPageName, redirect.PageName);
    }

    [Fact]
    public async Task OnPostAsync_ReturnsNotFound_WhenMissing()
    {
        // Arrange
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<ApiResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var existing = new ApiResourceProperty { Id = ExistingEntityId, Key = RemovedKey, Value = RemovedValue, ApiResourceId = ExistingEntityId };
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName(), Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var existing = new ApiResourceProperty { Id = ExistingEntityId, Key = ExistingKey, Value = ExistingValue, ApiResourceId = ExistingEntityId };
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName(), Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Properties(ctx.Object) { Resources = [new ApiResourceProperty { Id = ExistingEntityId, Key = PostedKey, Value = PostedValue }] };

        // Act
        await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Same(existing, onlyProperty);
        Assert.Equal(PostedKey, onlyProperty.Key);
        Assert.Equal(PostedValue, onlyProperty.Value);
        ctx.Verify(c => c.SaveChangesAsync(), Times.Once);
    }

    [Fact]
    public async Task OnPostAsync_PostedPropertyMatchingNothingPersisted_ChangesNothing()
    {
        // Arrange
        var existing = new ApiResourceProperty { Id = ExistingEntityId, Key = ExistingKey, Value = ExistingValue, ApiResourceId = ExistingEntityId };
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName(), Properties = [existing] };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
        ctx.Setup(c => c.SaveChangesAsync()).ReturnsAsync(TestValues.SavedRowCount);
        var model = new Properties(ctx.Object)
        {
            Resources =
            [
                new ApiResourceProperty { Id = ExistingEntityId, Key = ExistingKey, Value = ExistingValue },
                new ApiResourceProperty { Id = MissingEntityId, Key = PostedKey, Value = PostedValue },
            ]
        };

        // Act
        await model.OnPostAsync(ExistingEntityId);

        // Assert
        var onlyProperty = Assert.Single(resource.Properties);
        Assert.Same(existing, onlyProperty);
        Assert.Equal(ExistingKey, onlyProperty.Key);
        Assert.Equal(ExistingValue, onlyProperty.Value);
    }

    [Fact]
    public async Task OnPostAddRowAsync_AddsBlankRow_WhenFound()
    {
        // Arrange
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName() };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<ApiResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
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
        var resource = new ApiResource { Id = ExistingEntityId, Name = Generated.NewApiResourceName() };
        var mockSet = MockDbSetHelper.BuildMockDbSet([resource]);
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [new ApiResourceProperty { Id = ExistingEntityId, Key = ExistingKey, Value = ExistingValue }] };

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
        var mockSet = MockDbSetHelper.BuildMockDbSet(Array.Empty<ApiResource>());
        var ctx = new Mock<IConfigurationDbContext>(MockBehavior.Strict);
        ctx.Setup(c => c.ApiResources).Returns(mockSet.Object);
        var model = new Properties(ctx.Object) { Resources = [] };

        // Act
        var result = await model.OnPostRemoveRowAsync(MissingEntityId, TestValues.FirstRowIndex);

        // Assert
        Assert.IsType<NotFoundResult>(result);
    }
}
