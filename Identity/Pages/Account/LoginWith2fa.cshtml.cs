namespace Identity.Pages.Account;

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

[AllowAnonymous]
public class LoginWith2fa : PageModel
{
    internal const string InvalidAuthenticatorCodeMessage = "Invalid authenticator code.";

    private readonly SignInManager<IdentityUser<Guid>> _signInManager;

    public LoginWith2fa(SignInManager<IdentityUser<Guid>> signInManager)
    {
        _signInManager = signInManager;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new InputModel();

    public bool RememberMe { get; set; }

    public Uri? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync(bool rememberMe, Uri? returnUrl = null)
    {
        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();

        if (user == null)
        {
            throw new InvalidOperationException(UserMessages.UnableToLoadTwoFactorUser);
        }

        ReturnUrl = returnUrl;
        RememberMe = rememberMe;

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(bool rememberMe, Uri? returnUrl = null)
    {
        if (!ModelState.IsValid || IsNullOrWhiteSpace(Input.TwoFactorCode))
        {
            return Page();
        }

        var returnTo = returnUrl?.OriginalString ?? Url.Content(PageRoutes.ContentRoot);

        var user = await _signInManager.GetTwoFactorAuthenticationUserAsync();
        if (user is null)
        {
            throw new InvalidOperationException(UserMessages.UnableToLoadTwoFactorUser);
        }

        var authenticatorCode = Input.TwoFactorCode
            .Replace(" ", Empty, StringComparison.Ordinal)
            .Replace("-", Empty, StringComparison.Ordinal);

        var result = await _signInManager.TwoFactorAuthenticatorSignInAsync(authenticatorCode, rememberMe, Input.RememberMachine);

        if (result.Succeeded)
        {
            return Url.IsLocalUrl(returnTo) ? LocalRedirect(returnTo) : LocalRedirect(PageRoutes.ContentRoot);
        }

        if (result.IsLockedOut)
        {
            return RedirectToPage(PageRoutes.SiblingLockout);
        }

        ModelState.AddModelError(Empty, InvalidAuthenticatorCodeMessage);
        return Page();
    }

    public class InputModel
    {
        [Required]
        [StringLength(InputRules.LongestAuthenticatorCode, ErrorMessage = InputRules.LengthMessage, MinimumLength = InputRules.ShortestAuthenticatorCode)]
        [DataType(DataType.Text)]
        [Display(Name = InputLabels.AuthenticatorCode)]
        public string? TwoFactorCode { get; set; }

        [Display(Name = InputLabels.RememberMachine)]
        public bool RememberMachine { get; set; }
    }
}
