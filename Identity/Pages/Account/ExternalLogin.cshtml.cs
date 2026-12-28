namespace Identity.Pages.Account;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Claims;
using Azure.Messaging.ServiceBus;
using Duende.IdentityModel;
using Identity.Extensions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Azure;

[AllowAnonymous]
public class ExternalLogin : PageModel
{
    internal const string LoginPageName = "./Login";
    internal const string ExternalLoginPagePath = "/Account/ExternalLogin";
    internal const string CallbackPageHandler = "Callback";
    internal const string RegisterConfirmationPageName = "./RegisterConfirmation";
    internal const string LoadExternalLoginFailedMessage = "Error loading external login information.";
    internal const string LoadExternalLoginDuringConfirmationFailedMessage =
        "Error loading external login information during confirmation.";

    internal const string AccountAlreadyExistsErrorCode = "account-already-exists";
    internal const string RemoteErrorFormat = "Error from external provider: {0}";
    internal const string AccountLinkFailedFormat = "Unable to link your {0} account.";
    internal const string AccountAlreadyExistsFormat =
        "An account already exists for {0}. " +
        "Log in with that account, then link your {1} account from the External Logins page.";

    private readonly SignInManager<IdentityUser<Guid>> _signInManager;
    private readonly UserManager<IdentityUser<Guid>> _userManager;
    private readonly IUserStore<IdentityUser<Guid>> _userStore;
    private readonly IUserEmailStore<IdentityUser<Guid>> _emailStore;
    private readonly ServiceBusClient _serviceBusClient;
    private readonly AccountEmailSettings _accountEmailSettings;

    public ExternalLogin(
        SignInManager<IdentityUser<Guid>> signInManager,
        UserManager<IdentityUser<Guid>> userManager,
        IUserStore<IdentityUser<Guid>> userStore,
        IAzureClientFactory<ServiceBusClient> serviceBusClientFactory,
        AccountEmailSettings accountEmailSettings)
    {
        _signInManager = signInManager;
        _userManager = userManager;
        _userStore = userStore;
        _emailStore = (IUserEmailStore<IdentityUser<Guid>>)_userStore;
        _serviceBusClient = serviceBusClientFactory.CreateClient(ServiceBusNames.ClientName);
        _accountEmailSettings = accountEmailSettings;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new InputModel();

    public string? ProviderDisplayName { get; set; }

    public Uri? ReturnUrl { get; set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    [TempData]
    public string? ErrorCode { get; set; }

    public IActionResult OnGet() => RedirectToPage(LoginPageName);

    public IActionResult OnPost(string provider, Uri? returnUrl = null)
    {
        var redirectUrl = Url.Page(ExternalLoginPagePath, pageHandler: CallbackPageHandler, values: new { returnUrl = returnUrl?.OriginalString });
        var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
        return new ChallengeResult(provider, properties);
    }

    public async Task<IActionResult> OnGetCallbackAsync(Uri? returnUrl = null, string? remoteError = null)
    {
        var returnTo = returnUrl?.OriginalString ?? Url.Content(PageRoutes.ContentRoot);
        if (!IsNullOrWhiteSpace(remoteError))
        {
            ErrorMessage = Format(CultureInfo.InvariantCulture, RemoteErrorFormat, remoteError);
            return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
        }

        var info = await _signInManager.GetExternalLoginInfoAsync();
        if (info is null)
        {
            ErrorMessage = LoadExternalLoginFailedMessage;
            return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
        }

        var result = await _signInManager.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: false, bypassTwoFactor: true);
        if (result.Succeeded)
        {
            return Url.IsLocalUrl(returnTo) ? LocalRedirect(returnTo) : LocalRedirect(PageRoutes.ContentRoot);
        }

        if (result.IsLockedOut)
        {
            return RedirectToPage(PageRoutes.SiblingLockout);
        }

        var externalEmail = info.Principal.FindFirstValue(ClaimTypes.Email);
        if (IsNullOrWhiteSpace(externalEmail))
        {
            ReturnUrl = new Uri(returnTo, UriKind.RelativeOrAbsolute);
            ProviderDisplayName = info.ProviderDisplayName;
            return Page();
        }

        var existingUser = await _userManager.FindByEmailAsync(externalEmail);
        if (existingUser is not null)
        {
            ErrorMessage = AccountAlreadyExistsMessage(externalEmail, info.ProviderDisplayName);
            ErrorCode = AccountAlreadyExistsErrorCode;
            return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
        }

        var user = new IdentityUser<Guid>();
        await _userStore.SetUserNameAsync(user, externalEmail, HttpContext.RequestAborted);
        await _emailStore.SetEmailAsync(user, externalEmail, HttpContext.RequestAborted);
        if (bool.TryParse(info.Principal.FindFirstValue(JwtClaimTypes.EmailVerified), out var emailVerified) && emailVerified)
        {
            await _emailStore.SetEmailConfirmedAsync(user, true, HttpContext.RequestAborted);
        }

        var createResult = await _userManager.CreateAsync(user);
        if (!createResult.Succeeded)
        {
            ErrorMessage = Join(" ", createResult.Errors.Select(e => e.Description));
            return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
        }

        var redirect = await CompleteExternalRegistrationAsync(user, info, externalEmail, returnUrl);
        if (redirect is not null)
        {
            return redirect;
        }

        ErrorMessage = Format(CultureInfo.InvariantCulture, AccountLinkFailedFormat, info.ProviderDisplayName);
        return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
    }

    public async Task<IActionResult> OnPostConfirmationAsync(Uri? returnUrl = null)
    {
        var returnTo = returnUrl?.OriginalString ?? Url.Content(PageRoutes.ContentRoot);
        var info = await _signInManager.GetExternalLoginInfoAsync();
        if (info is null)
        {
            ErrorMessage = LoadExternalLoginDuringConfirmationFailedMessage;
            return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
        }

        if (ModelState.IsValid && !IsNullOrWhiteSpace(Input.Email))
        {
            var existingUser = await _userManager.FindByEmailAsync(Input.Email);
            if (existingUser is not null)
            {
                ErrorMessage = AccountAlreadyExistsMessage(Input.Email, info.ProviderDisplayName);
                ErrorCode = AccountAlreadyExistsErrorCode;
                return RedirectToPage(LoginPageName, new { ReturnUrl = returnTo });
            }

            var user = new IdentityUser<Guid>();
            await _userStore.SetUserNameAsync(user, Input.Email, HttpContext.RequestAborted);
            await _emailStore.SetEmailAsync(user, Input.Email, HttpContext.RequestAborted);
            var result = await _userManager.CreateAsync(user);
            if (result.Succeeded)
            {
                var redirect = await CompleteExternalRegistrationAsync(user, info, Input.Email, returnUrl);
                if (redirect is not null)
                {
                    return redirect;
                }
            }

            foreach (var error in result.Errors)
            {
                ModelState.AddModelError(Empty, error.Description);
            }
        }

        ProviderDisplayName = info.ProviderDisplayName;
        ReturnUrl = new Uri(returnTo, UriKind.RelativeOrAbsolute);
        return Page();
    }

    internal static string AccountAlreadyExistsMessage(string email, string? providerDisplayName) =>
        Format(CultureInfo.InvariantCulture, AccountAlreadyExistsFormat, email, providerDisplayName);

    private async Task<IActionResult?> CompleteExternalRegistrationAsync(
        IdentityUser<Guid> user,
        ExternalLoginInfo info,
        string email,
        Uri? returnUrl)
    {
        var result = await _userManager.AddLoginAsync(user, info);
        if (!result.Succeeded)
        {
            return null;
        }

        await _userManager.AddMissingClaimsAsync(user, info.Principal);

        if (!await _userManager.IsEmailConfirmedAsync(user))
        {
            var userId = await _userManager.GetUserIdAsync(user);
            var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
            var bytes = UTF8.GetBytes(code);
            code = Base64UrlEncode(bytes);
            var callbackUrl = Url.Page(
                PageRoutes.ConfirmEmail,
                pageHandler: null,
                values: new { userId, code },
                protocol: Request.Scheme);

            if (!IsNullOrWhiteSpace(callbackUrl))
            {
                var sbMessage = new ServiceBusMessage(_accountEmailSettings.ConfirmAccountHtml(new Uri(callbackUrl)))
                {
                    ReplyTo = _accountEmailSettings.Sender,
                    Subject = UserMessages.ConfirmEmailSubject,
                    To = email
                };
                var serviceBusSender = _serviceBusClient.CreateSender(ServiceBusNames.EmailQueueName);
                await serviceBusSender.SendMessageAsync(sbMessage, HttpContext.RequestAborted);
            }

            if (_userManager.Options.SignIn.RequireConfirmedAccount)
            {
                return RedirectToPage(RegisterConfirmationPageName, new { email });
            }
        }

        await _signInManager.SignInAsync(user, isPersistent: false, info.LoginProvider);
        var returnTo = returnUrl?.OriginalString ?? Url.Content(PageRoutes.ContentRoot);
        return Url.IsLocalUrl(returnTo) ? LocalRedirect(returnTo) : LocalRedirect(PageRoutes.ContentRoot);
    }

    public class InputModel
    {
        [Required]
        [EmailAddress]
        public string? Email { get; set; }
    }
}
