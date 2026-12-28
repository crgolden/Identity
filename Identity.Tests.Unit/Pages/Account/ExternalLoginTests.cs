namespace Identity.Tests.Unit.Pages.Account;

using System.Globalization;
using System.Security.Claims;
using Azure.Messaging.ServiceBus;
using Duende.IdentityModel;
using Identity.Pages.Account;
using Identity.Tests.Unit.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

[Collection(UnitCollection.Name)]
[Trait("Category", "Unit")]
public sealed class ExternalLoginTests
{
    private static readonly string ExternalProvider = Generated.NewSchemeName();

    private static readonly string ExternalProviderDisplayName = Generated.NewDisplayName();

    private static readonly Uri LocalReturnUrl = GeneratedUri.NewLocalReturnUrl();

    private static readonly Uri ExternalReturnUrl = GeneratedUri.NewExternalReturnUrl();

    [Fact]
    public void AccountAlreadyExistsMessage_NamesTheEmailAndTheProvider()
    {
        // Arrange
        var existingEmail = Generated.NewEmailAddress();

        // Act
        var message = ExternalLogin.AccountAlreadyExistsMessage(existingEmail, ExternalProviderDisplayName);

        // Assert
        Assert.Contains(existingEmail, message, StringComparison.Ordinal);
        Assert.Contains(ExternalProviderDisplayName, message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnGet_RedirectsToLoginPage()
    {
        // Arrange
        var harness = Create();

        // Act
        var result = harness.Model.OnGet();

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
    }

    [Fact]
    public void OnPost_ReturnsChallengeResultForProvider()
    {
        // Arrange
        var harness = Create();
        harness.SignIn
            .Setup(s => s.ConfigureExternalAuthenticationProperties(ExternalProvider, It.IsAny<string?>(), null))
            .Returns(new AuthenticationProperties());

        // Act
        var result = harness.Model.OnPost(ExternalProvider, LocalReturnUrl);

        // Assert
        var challenge = Assert.IsType<ChallengeResult>(result);
        Assert.Contains(ExternalProvider, challenge.AuthenticationSchemes);
    }

    [Fact]
    public async Task OnGetCallbackAsync_RemoteError_RedirectsToLogin()
    {
        // Arrange
        var harness = Create();
        var remoteFailureReason = Generated.NewFailureReason();

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl, remoteFailureReason);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Contains(remoteFailureReason, harness.Model.ErrorMessage, StringComparison.Ordinal);
        harness.SignIn.Verify(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task OnGetCallbackAsync_InfoNull_RedirectsToLogin()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync((ExternalLoginInfo?)null);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Equal(ExternalLogin.LoadExternalLoginFailedMessage, harness.Model.ErrorMessage);
    }

    [Fact]
    public async Task OnGetCallbackAsync_SignInSucceeds_LocalReturnUrl_LocalRedirects()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(LocalReturnUrl.OriginalString, redirect.Url);
    }

    [Fact]
    public async Task OnGetCallbackAsync_SignInSucceeds_NonLocalReturnUrl_RedirectsToRoot()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(ExternalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(PageRoutes.ContentRoot, redirect.Url);
    }

    [Fact]
    public async Task OnGetCallbackAsync_LockedOut_RedirectsToLockout()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.LockedOut);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(PageRoutes.SiblingLockout, redirect.PageName);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_NoExistingUser_CreatesAccountAndSignsIn()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(LocalReturnUrl.OriginalString, redirect.Url);
        harness.UserMgr.Verify(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()), Times.Once);
        harness.UserMgr.Verify(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>()), Times.Once);
        harness.SignIn.Verify(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), false, ExternalProvider), Times.Once);
        Assert.Null(harness.Model.Input.Email);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_NoExistingUser_StoresTheExternalEmailAsUserNameAndEmail()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);

        // Act
        await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        harness.EmailStore.Verify(s => s.SetUserNameAsync(It.IsAny<IdentityUser<Guid>>(), externalEmail, It.IsAny<CancellationToken>()), Times.Once);
        harness.EmailStore.Verify(s => s.SetEmailAsync(It.IsAny<IdentityUser<Guid>>(), externalEmail, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnGetCallbackAsync_EmailVerifiedClaimTrue_SkipsConfirmationEmailAndSignsInImmediately()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: true);
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail, emailVerified: true));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.IsEmailConfirmedAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(true);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(LocalReturnUrl.OriginalString, redirect.Url);
        harness.EmailStore.Verify(s => s.SetEmailConfirmedAsync(It.IsAny<IdentityUser<Guid>>(), true, It.IsAny<CancellationToken>()), Times.Once);
        harness.Sender.Verify(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.SignIn.Verify(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), false, ExternalProvider), Times.Once);
    }

    [Fact]
    public async Task OnGetCallbackAsync_EmailVerifiedClaimFalse_DoesNotConfirmEmail()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: true);
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail, emailVerified: false));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<RedirectToPageResult>(result);
        harness.EmailStore.Verify(s => s.SetEmailConfirmedAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
        harness.Sender.Verify(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_ExistingUser_RedirectsToLoginWithoutCreatingAccount()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync(new IdentityUser<Guid> { Email = externalEmail });

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Equal(ExternalLogin.AccountAlreadyExistsMessage(externalEmail, ExternalProviderDisplayName), harness.Model.ErrorMessage);
        Assert.Contains(externalEmail, harness.Model.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains(ExternalProviderDisplayName, harness.Model.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(ExternalLogin.AccountAlreadyExistsErrorCode, harness.Model.ErrorCode);
        harness.UserMgr.Verify(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()), Times.Never);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_CreateFails_RedirectsToLoginWithTheErrors()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        var failureReason = Generated.NewFailureReason();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = failureReason }));

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Equal(failureReason, harness.Model.ErrorMessage);
        Assert.Null(harness.Model.ErrorCode);
        harness.UserMgr.Verify(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>()), Times.Never);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_CreateFailsTwice_JoinsTheErrorsWithASpace()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        var firstReason = Generated.NewFailureReason();
        var secondReason = Generated.NewFailureReason();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = firstReason }, new IdentityError { Description = secondReason }));

        // Act
        await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        Assert.Equal($"{firstReason} {secondReason}", harness.Model.ErrorMessage);
    }

    [Fact]
    public async Task OnGetCallbackAsync_NewAccount_CopiesTheMissingExternalClaimsAndSendsTheConfirmation()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: true);
        var externalEmail = Generated.NewEmailAddress();
        var info = BuildLoginInfo(externalEmail);
        var sent = new List<ServiceBusMessage>();
        harness.Sender.Setup(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()))
            .Callback<ServiceBusMessage, CancellationToken>((message, _) => sent.Add(message))
            .Returns(Task.CompletedTask);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(info);
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);

        // Act
        await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        harness.UserMgr.Verify(
            u => u.AddClaimsAsync(
                It.IsAny<IdentityUser<Guid>>(),
                It.Is<IEnumerable<Claim>>(claims => claims.Any(c => string.Equals(c.Type, ClaimTypes.Email, StringComparison.Ordinal) && string.Equals(c.Value, externalEmail, StringComparison.Ordinal)))),
            Times.Once);
        var message = Assert.Single(sent);
        Assert.Equal(externalEmail, message.To);
        Assert.Equal(harness.EmailSettings.Sender, message.ReplyTo);
        Assert.Equal(UserMessages.ConfirmEmailSubject, message.Subject);
    }

    [Fact]
    public async Task OnGetCallbackAsync_WithEmailClaim_AddLoginFails_RedirectsToLoginWithTheUnableToLinkError()
    {
        // Arrange
        var harness = Create();
        var externalEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(externalEmail));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);
        harness.UserMgr.Setup(u => u.FindByEmailAsync(externalEmail)).ReturnsAsync((IdentityUser<Guid>?)null);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = Generated.NewFailureReason() }));

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Contains(ExternalProviderDisplayName, harness.Model.ErrorMessage, StringComparison.Ordinal);
        harness.SignIn.Verify(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task OnGetCallbackAsync_RequiresRegistration_NoEmailClaim_ReturnsPageWithoutInputEmail()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(email: null));
        harness.SignIn.Setup(s => s.ExternalLoginSignInAsync(It.IsAny<string>(), It.IsAny<string>(), false, true)).ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        // Act
        var result = await harness.Model.OnGetCallbackAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Null(harness.Model.Input.Email);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_InfoNull_RedirectsToLogin()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync((ExternalLoginInfo?)null);

        // Act
        var result = await harness.Model.OnPostConfirmationAsync();

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Equal(ExternalLogin.LoadExternalLoginDuringConfirmationFailedMessage, harness.Model.ErrorMessage);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_ModelStateInvalid_ReturnsPage()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.Model.ModelState.AddModelError(Generated.NewModelStateKey(), Generated.NewFailureReason());
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.Equal(ExternalProviderDisplayName, harness.Model.ProviderDisplayName);
        Assert.Equal(LocalReturnUrl, harness.Model.ReturnUrl);
        harness.UserMgr.Verify(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()), Times.Never);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_ExistingUser_RedirectsToLoginWithoutCreatingAccount()
    {
        // Arrange
        var harness = Create();
        var existingEmail = Generated.NewEmailAddress();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo(existingEmail));
        harness.UserMgr.Setup(u => u.FindByEmailAsync(existingEmail)).ReturnsAsync(new IdentityUser<Guid> { Email = existingEmail });
        harness.Model.Input = new ExternalLogin.InputModel { Email = existingEmail };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.LoginPageName, redirect.PageName);
        Assert.Equal(ExternalLogin.AccountAlreadyExistsMessage(existingEmail, ExternalProviderDisplayName), harness.Model.ErrorMessage);
        Assert.Equal(ExternalLogin.AccountAlreadyExistsErrorCode, harness.Model.ErrorCode);
        harness.UserMgr.Verify(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()), Times.Never);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_EmailBlank_ReturnsPage()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.Model.Input = new ExternalLogin.InputModel { Email = null };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<PageResult>(result);
        harness.UserMgr.Verify(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>()), Times.Never);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateFails_AddsErrorsAndReturnsPage()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = Generated.NewFailureReason() }));
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<PageResult>(result);
        Assert.False(harness.Model.ModelState.IsValid);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_AddLoginFails_ReturnsPage()
    {
        // Arrange
        var harness = Create();
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = Generated.NewFailureReason() }));
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        Assert.IsType<PageResult>(result);
        harness.Sender.Verify(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_RequireConfirmed_SendsEmailAndRedirectsToRegisterConfirmation()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: true);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        var confirmingEmail = Generated.NewEmailAddress();
        harness.Model.Input = new ExternalLogin.InputModel { Email = confirmingEmail };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.RegisterConfirmationPageName, redirect.PageName);
        Assert.Equal(confirmingEmail, redirect.RouteValues?[nameof(ExternalLogin.InputModel.Email)]);
        harness.Sender.Verify(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Once);
        harness.SignIn.Verify(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>()), Times.Never);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_StoresTheTypedEmailAsUserNameAndEmail()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: false);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        var typedEmail = Generated.NewEmailAddress();
        harness.Model.Input = new ExternalLogin.InputModel { Email = typedEmail };

        // Act
        await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        harness.EmailStore.Verify(s => s.SetUserNameAsync(It.IsAny<IdentityUser<Guid>>(), typedEmail, It.IsAny<CancellationToken>()), Times.Once);
        harness.EmailStore.Verify(s => s.SetEmailAsync(It.IsAny<IdentityUser<Guid>>(), typedEmail, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_NoConfirm_LocalReturn_SignsInAndLocalRedirects()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: false);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(LocalReturnUrl.OriginalString, redirect.Url);
        harness.SignIn.Verify(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), false, ExternalProvider), Times.Once);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_NoConfirm_NonLocalReturn_RedirectsToRoot()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: false);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.SignIn.Setup(s => s.SignInAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<string?>())).Returns(Task.CompletedTask);
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(ExternalReturnUrl);

        // Assert
        var redirect = Assert.IsType<LocalRedirectResult>(result);
        Assert.Equal(PageRoutes.ContentRoot, redirect.Url);
    }

    [Fact]
    public async Task OnPostConfirmationAsync_CreateSucceeds_CallbackUrlNull_SkipsEmailAndStillRedirects()
    {
        // Arrange
        var harness = Create(requireConfirmedAccount: true);
        harness.Url.Setup(u => u.RouteUrl(It.IsAny<UrlRouteContext>())).Returns((string?)null);
        harness.SignIn.Setup(s => s.GetExternalLoginInfoAsync(It.IsAny<string?>())).ReturnsAsync(BuildLoginInfo());
        harness.UserMgr.Setup(m => m.CreateAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(IdentityResult.Success);
        harness.UserMgr.Setup(m => m.AddLoginAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<ExternalLoginInfo>())).ReturnsAsync(IdentityResult.Success);
        harness.Model.Input = new ExternalLogin.InputModel { Email = Generated.NewEmailAddress() };

        // Act
        var result = await harness.Model.OnPostConfirmationAsync(LocalReturnUrl);

        // Assert
        var redirect = Assert.IsType<RedirectToPageResult>(result);
        Assert.Equal(ExternalLogin.RegisterConfirmationPageName, redirect.PageName);
        harness.Sender.Verify(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static ExternalLoginInfo BuildLoginInfo() => BuildLoginInfo(Generated.NewEmailAddress());

    private static ExternalLoginInfo BuildLoginInfo(string? email, bool? emailVerified = null)
    {
        var claims = new List<Claim>();
        if (email is not null)
        {
            claims.Add(new Claim(ClaimTypes.Email, email));
        }

        if (emailVerified.HasValue)
        {
            claims.Add(new Claim(
                JwtClaimTypes.EmailVerified,
                emailVerified.Value.ToString(CultureInfo.InvariantCulture)));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Generated.NewSchemeName()));
        return new ExternalLoginInfo(principal, ExternalProvider, Generated.NewProviderKey(), ExternalProviderDisplayName);
    }

    private static (IAzureClientFactory<ServiceBusClient> Factory, Mock<ServiceBusSender> Sender) CreateServiceBusFactory()
    {
        var sender = new Mock<ServiceBusSender>(MockBehavior.Strict);
        sender.Setup(s => s.SendMessageAsync(It.IsAny<ServiceBusMessage>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var client = new Mock<ServiceBusClient>(MockBehavior.Strict);
        client.Setup(c => c.CreateSender(ServiceBusNames.EmailQueueName)).Returns(sender.Object);
        var factory = new Mock<IAzureClientFactory<ServiceBusClient>>(MockBehavior.Strict);
        factory.Setup(f => f.CreateClient(ServiceBusNames.ClientName)).Returns(client.Object);
        return (factory.Object, sender);
    }

    private static (ExternalLogin Model, Mock<SignInManager<IdentityUser<Guid>>> SignIn, Mock<UserManager<IdentityUser<Guid>>> UserMgr, Mock<ServiceBusSender> Sender, Mock<IUrlHelper> Url, Mock<IUserEmailStore<IdentityUser<Guid>>> EmailStore, AccountEmailSettings EmailSettings) Create(bool requireConfirmedAccount = false)
    {
        var emailStore = new Mock<IUserEmailStore<IdentityUser<Guid>>>(MockBehavior.Strict);
        emailStore.Setup(s => s.SetUserNameAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        emailStore.Setup(s => s.SetEmailAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        emailStore.Setup(s => s.SetEmailConfirmedAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<bool>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var store = emailStore.As<IUserStore<IdentityUser<Guid>>>();

        var identityOptions = new IdentityOptions();
        identityOptions.SignIn.RequireConfirmedAccount = requireConfirmedAccount;
        var options = Options.Create(identityOptions);

        var userManager = new Mock<UserManager<IdentityUser<Guid>>>(
            MockBehavior.Strict,
            store.Object,
            options,
            new Mock<IPasswordHasher<IdentityUser<Guid>>>(MockBehavior.Strict).Object,
            Enumerable.Empty<IUserValidator<IdentityUser<Guid>>>(),
            Enumerable.Empty<IPasswordValidator<IdentityUser<Guid>>>(),
            new Mock<ILookupNormalizer>(MockBehavior.Strict).Object,
            new IdentityErrorDescriber(),
            MockHelpers.ServiceProviderWithNoServices(),
            NullLogger<UserManager<IdentityUser<Guid>>>.Instance);
        userManager.SetupProperty(u => u.Logger);
        userManager.Setup(u => u.IsEmailConfirmedAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(false);
        userManager.SetupGet(u => u.SupportsUserEmail).Returns(true);
        userManager.Setup(u => u.GetUserIdAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(Generated.NewUserId().ToString());
        userManager.Setup(u => u.GenerateEmailConfirmationTokenAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(Generated.NewEmailConfirmationToken());
        userManager.Setup(u => u.GetClaimsAsync(It.IsAny<IdentityUser<Guid>>())).ReturnsAsync(new List<Claim>());
        userManager.Setup(u => u.AddClaimsAsync(It.IsAny<IdentityUser<Guid>>(), It.IsAny<IEnumerable<Claim>>())).ReturnsAsync(IdentityResult.Success);
        userManager.Setup(u => u.FindByEmailAsync(It.IsAny<string>())).ReturnsAsync((IdentityUser<Guid>?)null);

        var signIn = new Mock<SignInManager<IdentityUser<Guid>>>(
            MockBehavior.Strict,
            userManager.Object,
            new Mock<IHttpContextAccessor>(MockBehavior.Strict).Object,
            new Mock<IUserClaimsPrincipalFactory<IdentityUser<Guid>>>(MockBehavior.Strict).Object,
            options,
            NullLogger<SignInManager<IdentityUser<Guid>>>.Instance,
            new Mock<IAuthenticationSchemeProvider>(MockBehavior.Strict).Object,
            new Mock<IUserConfirmation<IdentityUser<Guid>>>(MockBehavior.Strict).Object);
        signIn.SetupProperty(s => s.Logger);

        var (factory, sender) = CreateServiceBusFactory();

        var url = new Mock<IUrlHelper>(MockBehavior.Strict);
        url.Setup(u => u.Content(PageRoutes.ContentRoot)).Returns(Generated.NewLocalPath());
        url.Setup(u => u.IsLocalUrl(It.IsAny<string?>())).Returns<string?>(u => u is not null && u.StartsWith('/', StringComparison.Ordinal));
        var routeData = new RouteData();
        routeData.Values[AspNetRouteConstants.PageRouteValueName] = ExternalLogin.ExternalLoginPagePath;
        url.SetupGet(u => u.ActionContext).Returns(new ActionContext(new DefaultHttpContext(), routeData, new ActionDescriptor()));
        url.Setup(u => u.RouteUrl(It.IsAny<UrlRouteContext>())).Returns(Generated.NewCallbackAddress());

        var emailSettings = TestValues.NewAccountEmailSettings();
        var model = new ExternalLogin(signIn.Object, userManager.Object, store.Object, factory, emailSettings)
        {
            Url = url.Object,
            PageContext = new PageContext { HttpContext = new DefaultHttpContext() },
        };

        return (model, signIn, userManager, sender, url, emailStore, emailSettings);
    }
}
