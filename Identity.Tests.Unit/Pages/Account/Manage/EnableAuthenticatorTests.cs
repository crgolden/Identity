namespace Identity.Tests.Unit.Pages.Account.Manage;

using System.Security.Claims;
using System.Text.Encodings.Web;
using Identity.Pages.Account.Manage;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public class EnableAuthenticatorTests
{
    private const int NoRecoveryCodes = 0;

    private static readonly string AuthenticatorKey = Generated.NewAuthenticatorKey();

    private static readonly IOptions<AuthenticatorOptions> IssuerOptions = Options.Create(new AuthenticatorOptions(Generated.NewDisplayName()));

    [Fact]
    public void Constructor_NullDependency_ExpectedBehavior()
    {
        // Arrange
        var urlEncoderMock = new Mock<UrlEncoder>(MockBehavior.Strict);

        var userManager = MockHelpers.MockUserManager().Object;

        // Act
        var model = new EnableAuthenticator(userManager, urlEncoderMock.Object, IssuerOptions);

        // Assert
        Assert.NotNull(model);
    }

    [Fact]
    public async Task OnPostAsync_UserNotFound_ReturnsNotFoundObjectResult()
    {
        // Arrange
        var userManagerMock = MockHelpers.MockUserManager();
        var urlEncoder = UrlEncoder.Default;

        var expectedId = Generated.NewUserId().ToString();
        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>()))
            .ReturnsAsync((IdentityUser<Guid>?)null);
        userManagerMock.Setup(um => um.GetUserId(It.IsAny<ClaimsPrincipal>()))
            .Returns(expectedId);

        var model = new EnableAuthenticator(userManagerMock.Object, urlEncoder, IssuerOptions);

        // Act
        var result = await model.OnPostAsync();

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        var message = Assert.IsType<string>(notFound.Value);
        Assert.Contains(expectedId, message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnPostAsync_ModelStateInvalid_ReturnsPageResult()
    {
        // Arrange
        var userManagerMock = MockHelpers.MockUserManager();
        var urlEncoder = UrlEncoder.Default;

        var user = new IdentityUser<Guid> { Id = Generated.NewUserId() };
        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user);
        userManagerMock.Setup(um => um.GetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(AuthenticatorKey);
        userManagerMock.Setup(um => um.GetEmailAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(Generated.NewEmailAddress());
        userManagerMock.Setup(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(IdentityResult.Success);

        var model = new EnableAuthenticator(userManagerMock.Object, urlEncoder, IssuerOptions);
        model.ModelState.AddModelError(Generated.NewModelStateKey(), Generated.NewValidationMessage());

        // Act
        var result = await model.OnPostAsync();

        // Assert
        Assert.IsType<PageResult>(result);
    }

    [Fact]
    public async Task OnPostAsync_InvalidVerificationCode_AddsModelErrorAndReturnsPage()
    {
        // Arrange
        var userManagerMock = MockHelpers.MockUserManager();
        var urlEncoder = UrlEncoder.Default;

        var user = new IdentityUser<Guid> { Id = Generated.NewUserId() };

        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user);
        userManagerMock.Setup(um => um.GetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(AuthenticatorKey);
        userManagerMock.Setup(um => um.GetEmailAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(Generated.NewEmailAddress());
        userManagerMock.Setup(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(IdentityResult.Success);

        var stripped = Generated.NewVerificationCode();
        var rawCode = Generated.WithFormattingSeparators(stripped);

        userManagerMock.Setup(um => um.VerifyTwoFactorTokenAsync(
                It.IsAny<IdentityUser<Guid>>(),
                It.IsAny<string>(),
                It.Is<string>(s => s == stripped)))
            .ReturnsAsync(false);

        var model = new EnableAuthenticator(userManagerMock.Object, urlEncoder, IssuerOptions)
        {
            Input = new EnableAuthenticator.InputModel { Code = rawCode }
        };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.True(model.ModelState.ContainsKey(EnableAuthenticator.CodeModelStateKey));
        var error = model.ModelState[EnableAuthenticator.CodeModelStateKey]?.Errors.FirstOrDefault();
        Assert.NotNull(error);
        Assert.Equal(EnableAuthenticator.InvalidVerificationCodeMessage, error.ErrorMessage);
    }

    [Fact]
    public async Task OnPostAsync_ValidTokenAndNoRecoveryCodesLeft_RedirectsToShowRecoveryCodes()
    {
        // Arrange
        var freshlyGeneratedCodes = new[]
        {
            Generated.NewRecoveryCode(),
            Generated.NewRecoveryCode(),
            Generated.NewRecoveryCode()
        };
        var userManagerMock = MockUserManagerForVerifiedAuthenticator(
            existingRecoveryCount: NoRecoveryCodes,
            freshlyGeneratedCodes);

        var model = new EnableAuthenticator(userManagerMock.Object, UrlEncoder.Default, IssuerOptions)
        {
            Input = new EnableAuthenticator.InputModel { Code = BuildVerificationCode() }
        };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingShowRecoveryCodes, redirect.PageName);
        Assert.Equal(EnableAuthenticator.AuthenticatorVerifiedMessage, model.StatusMessage);
        Assert.Equal(freshlyGeneratedCodes, model.RecoveryCodes);
        userManagerMock.Verify(um => um.SetTwoFactorEnabledAsync(It.IsAny<IdentityUser<Guid>>(), true), Times.Once);
    }

    [Fact]
    public async Task OnPostAsync_ValidTokenAndRecoveryCodesRemaining_RedirectsToTwoFactorAuthentication()
    {
        // Arrange
        var remainingRecoveryCount = Generated.NewRecoveryCodeCount();
        var userManagerMock = MockUserManagerForVerifiedAuthenticator(
            remainingRecoveryCount,
            [Generated.NewRecoveryCode()]);

        var model = new EnableAuthenticator(userManagerMock.Object, UrlEncoder.Default, IssuerOptions)
        {
            Input = new EnableAuthenticator.InputModel { Code = BuildVerificationCode() }
        };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingTwoFactorAuthentication, redirect.PageName);
        Assert.Equal(EnableAuthenticator.AuthenticatorVerifiedMessage, model.StatusMessage);
        Assert.Empty(model.RecoveryCodes);
        userManagerMock.Verify(um => um.SetTwoFactorEnabledAsync(It.IsAny<IdentityUser<Guid>>(), true), Times.Once);
    }

    [Fact]
    public async Task OnGetAsync_UserNotFound_ReturnsNotFoundWithMessage()
    {
        // Arrange
        var userManagerMock = MockHelpers.MockUserManager();

        var expectedId = Generated.NewUserId().ToString();
        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>()))
            .ReturnsAsync((IdentityUser<Guid>?)null);
        userManagerMock.Setup(um => um.GetUserId(It.IsAny<ClaimsPrincipal>()))
            .Returns(expectedId);

        var urlEncoder = UrlEncoder.Default;

        var pageModel = new EnableAuthenticator(userManagerMock.Object, urlEncoder, IssuerOptions);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, expectedId)], Generated.NewSchemeName()));
        pageModel.PageContext = new PageContext { HttpContext = new DefaultHttpContext { User = principal } };

        // Act
        var result = await pageModel.OnGetAsync();

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        Assert.Equal(UserMessages.UnableToLoadUser(expectedId), notFound.Value);
    }

    [Fact]
    public async Task OnPostAsync_ValidModelStateWithBlankCode_ReRendersWithoutVerifying()
    {
        // Arrange
        var userManagerMock = MockUserManagerForVerifiedAuthenticator(Generated.NewRecoveryCodeCount(), [Generated.NewRecoveryCode()]);
        var model = new EnableAuthenticator(userManagerMock.Object, UrlEncoder.Default, IssuerOptions)
        {
            Input = new EnableAuthenticator.InputModel { Code = Generated.NewBlank() }
        };

        // Act
        var result = await model.OnPostAsync();

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.NotNull(model.SharedKey);
        userManagerMock.Verify(um => um.VerifyTwoFactorTokenAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task OnPostAsync_InvalidModelState_ReloadsTheSharedKeyAndUri()
    {
        // Arrange
        var userManagerMock = MockUserManagerForVerifiedAuthenticator(Generated.NewRecoveryCodeCount(), [Generated.NewRecoveryCode()]);
        var model = new EnableAuthenticator(userManagerMock.Object, UrlEncoder.Default, IssuerOptions);
        model.ModelState.AddModelError(Generated.NewModelStateKey(), Generated.NewValidationMessage());

        // Act
        await model.OnPostAsync();

        // Assert
        Assert.NotNull(model.SharedKey);
        Assert.NotNull(model.AuthenticatorUri);
    }

    [Fact]
    public async Task OnPostAsync_InvalidVerificationCode_ReloadsTheSharedKeyAndUri()
    {
        // Arrange
        var userManagerMock = MockUserManagerForVerifiedAuthenticator(Generated.NewRecoveryCodeCount(), [Generated.NewRecoveryCode()]);
        userManagerMock.Setup(um => um.VerifyTwoFactorTokenAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(false);
        var model = new EnableAuthenticator(userManagerMock.Object, UrlEncoder.Default, IssuerOptions)
        {
            Input = new EnableAuthenticator.InputModel { Code = BuildVerificationCode() }
        };

        // Act
        await model.OnPostAsync();

        // Assert
        Assert.NotNull(model.SharedKey);
        Assert.NotNull(model.AuthenticatorUri);
    }

    [Fact]
    public async Task OnGetAsync_StoredKey_ShowsItLowercasedInSeparatedGroups()
    {
        // Arrange
        var storedKey = Generated.NewAuthenticatorKey();
        var userManagerMock = MockUserManagerWithKeyAndEmail(storedKey, Generated.NewEmailAddress());
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        var groups = Assert.IsType<string>(model.SharedKey).Split(EnableAuthenticator.SharedKeyGroupSeparator);
        Assert.Equal(storedKey.ToLowerInvariant(), string.Concat(groups));
        Assert.All(groups, g => Assert.Equal(EnableAuthenticator.SharedKeyGroupLength, g.Length));
    }

    [Fact]
    public async Task OnGetAsync_StoredKeyAndEmail_BuildsAUriCarryingTheKeyAndTheEncodedEmail()
    {
        // Arrange
        var storedKey = Generated.NewAuthenticatorKey();
        var email = Generated.NewEmailAddress();
        var userManagerMock = MockUserManagerWithKeyAndEmail(storedKey, email);
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        Assert.NotNull(model.AuthenticatorUri);
        Assert.Contains(storedKey, model.AuthenticatorUri?.OriginalString, StringComparison.Ordinal);
        Assert.Contains(UrlEncoder.Default.Encode(email), model.AuthenticatorUri?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnGetAsync_StoredKeyAndEmail_NamesTheConfiguredIssuerInTheUri()
    {
        // Arrange
        var userManagerMock = MockUserManagerWithKeyAndEmail(Generated.NewAuthenticatorKey(), Generated.NewEmailAddress());
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        Assert.Contains(UrlEncoder.Default.Encode(IssuerOptions.Value.Issuer), model.AuthenticatorUri?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnGetAsync_NoEmail_ShowsTheKeyWithoutAUri()
    {
        // Arrange
        var userManagerMock = MockUserManagerWithKeyAndEmail(Generated.NewAuthenticatorKey(), null);
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        Assert.NotNull(model.SharedKey);
        Assert.Null(model.AuthenticatorUri);
    }

    [Fact]
    public async Task OnGetAsync_NoStoredKey_ResetsAndShowsTheNewKey()
    {
        // Arrange
        var newKey = Generated.NewAuthenticatorKey();
        var userManagerMock = MockUserManagerWithKeyAndEmail(newKey, Generated.NewEmailAddress());
        userManagerMock.SetupSequence(um => um.GetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync((string?)null)
            .ReturnsAsync(newKey);
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        userManagerMock.Verify(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()), Times.Once);
        Assert.Contains(newKey, model.AuthenticatorUri?.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnGetAsync_StoredKey_DoesNotReset()
    {
        // Arrange
        var userManagerMock = MockUserManagerWithKeyAndEmail(Generated.NewAuthenticatorKey(), Generated.NewEmailAddress());
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        await model.OnGetAsync();

        // Assert
        userManagerMock.Verify(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()), Times.Never);
    }

    [Fact]
    public async Task OnGetAsync_NoKeyEvenAfterReset_ShowsNothing()
    {
        // Arrange
        var userManagerMock = MockUserManagerWithKeyAndEmail(null, Generated.NewEmailAddress());
        var model = CreateSignedInModel(userManagerMock.Object);

        // Act
        var result = await model.OnGetAsync();

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Null(model.SharedKey);
        Assert.Null(model.AuthenticatorUri);
    }

    private static Mock<UserManager<IdentityUser<Guid>>> MockUserManagerWithKeyAndEmail(string? storedKey, string? email)
    {
        var userManagerMock = MockHelpers.MockUserManager();
        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(new IdentityUser<Guid> { Id = Generated.NewUserId() });
        userManagerMock.Setup(um => um.GetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(storedKey);
        userManagerMock.Setup(um => um.GetEmailAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(email);
        userManagerMock.Setup(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        return userManagerMock;
    }

    private static EnableAuthenticator CreateSignedInModel(UserManager<IdentityUser<Guid>> userManager)
    {
        var model = new EnableAuthenticator(userManager, UrlEncoder.Default, IssuerOptions);
        model.PageContext = new PageContext { HttpContext = new DefaultHttpContext() };
        return model;
    }

    private static string BuildVerificationCode() => Generated.NewVerificationCode();

    private static Mock<UserManager<IdentityUser<Guid>>> MockUserManagerForVerifiedAuthenticator(
        int existingRecoveryCount,
        string[] freshlyGeneratedCodes)
    {
        var userManagerMock = MockHelpers.MockUserManager();
        var enablingUser = new IdentityUser<Guid>
        {
            Id = Generated.NewUserId(),
            UserName = Generated.NewUserName(),
            Email = Generated.NewEmailAddress()
        };

        userManagerMock.Setup(um => um.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(enablingUser);
        userManagerMock.Setup(um => um.VerifyTwoFactorTokenAsync(
                It.IsAny<IdentityUser<Guid>>(),
                It.IsAny<string>(),
                It.IsAny<string>()))
            .ReturnsAsync(true);
        userManagerMock.Setup(um => um.SetTwoFactorEnabledAsync(It.IsAny<IdentityUser<Guid>>(), true))
            .ReturnsAsync(IdentityResult.Success);
        userManagerMock.Setup(um => um.GetUserIdAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(enablingUser.Id.ToString());
        userManagerMock.Setup(um => um.CountRecoveryCodesAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(existingRecoveryCount);
        userManagerMock.Setup(um => um.GenerateNewTwoFactorRecoveryCodesAsync(It.IsAny<IdentityUser<Guid>>(), EnableAuthenticator.RecoveryCodeCount))
            .ReturnsAsync(freshlyGeneratedCodes);
        userManagerMock.Setup(um => um.GetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(Generated.NewAuthenticatorKey());
        userManagerMock.Setup(um => um.GetEmailAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(enablingUser.Email);
        userManagerMock.Setup(um => um.ResetAuthenticatorKeyAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(IdentityResult.Success);

        return userManagerMock;
    }
}
