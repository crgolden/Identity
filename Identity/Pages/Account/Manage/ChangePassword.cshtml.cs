namespace Identity.Pages.Account.Manage;

using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

public class ChangePassword : PageModel
{
    internal const string SetPasswordPageName = "./SetPassword";

    internal const string PasswordChangedMessage =
        "Your password has been changed.";

    private readonly UserManager<IdentityUser<Guid>> _userManager;
    private readonly SignInManager<IdentityUser<Guid>> _signInManager;

    public ChangePassword(
        UserManager<IdentityUser<Guid>> userManager,
        SignInManager<IdentityUser<Guid>> signInManager)
    {
        ThrowIfNull(userManager);
        ThrowIfNull(signInManager);
        _userManager = userManager;
        _signInManager = signInManager;
    }

    [BindProperty]
    public InputModel Input { get; set; } = new InputModel();

    [TempData]
    public string? StatusMessage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound(UserMessages.UnableToLoadUser(_userManager.GetUserId(User)));
        }

        var hasPassword = await _userManager.HasPasswordAsync(user);
        if (!hasPassword)
        {
            return RedirectToPage(SetPasswordPageName);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || IsNullOrWhiteSpace(Input.OldPassword) || IsNullOrWhiteSpace(Input.NewPassword))
        {
            return Page();
        }

        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound(UserMessages.UnableToLoadUser(_userManager.GetUserId(User)));
        }

        var changePasswordResult = await _userManager.ChangePasswordAsync(user, Input.OldPassword, Input.NewPassword);
        if (!changePasswordResult.Succeeded)
        {
            foreach (var error in changePasswordResult.Errors)
            {
                ModelState.AddModelError(Empty, error.Description);
            }

            return Page();
        }

        await _signInManager.RefreshSignInAsync(user);
        StatusMessage = PasswordChangedMessage;

        return RedirectToPage();
    }

    public class InputModel
    {
        [Required]
        [DataType(DataType.Password)]
        [Display(Name = InputLabels.CurrentPassword)]
        public string? OldPassword { get; set; }

        [Required]
        [StringLength(InputRules.LongestPassword, ErrorMessage = InputRules.LengthMessage, MinimumLength = InputRules.ShortestPassword)]
        [DataType(DataType.Password)]
        [Display(Name = InputLabels.NewPassword)]
        public string? NewPassword { get; set; }

        [DataType(DataType.Password)]
        [Display(Name = InputLabels.ConfirmNewPassword)]
        [Compare(nameof(NewPassword), ErrorMessage = InputRules.NewPasswordsDifferMessage)]
        public string? ConfirmPassword { get; set; }
    }
}
