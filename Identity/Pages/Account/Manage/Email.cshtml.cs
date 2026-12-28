namespace Identity.Pages.Account.Manage;

using System.ComponentModel.DataAnnotations;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Azure;
using static System.String;
using static System.Text.Encoding;
using static Microsoft.AspNetCore.WebUtilities.WebEncoders;

public class Email : PageModel
{
    internal const string EmailChangeLinkSentMessage =
        "Confirmation link to change email sent. Please check your email.";

    internal const string EmailUnchangedMessage =
        "Your email is unchanged.";

    internal const string VerificationEmailSentMessage =
        "Verification email sent. Please check your email.";

    internal const string NoEmailToVerifyMessage =
        "There is no email address on your account to verify.";

    private readonly UserManager<IdentityUser<Guid>> _userManager;
    private readonly ServiceBusClient _serviceBusClient;
    private readonly AccountEmailSettings _accountEmailSettings;

    public Email(
        UserManager<IdentityUser<Guid>> userManager,
        IAzureClientFactory<ServiceBusClient> serviceBusClientFactory,
        AccountEmailSettings accountEmailSettings)
    {
        _userManager = userManager;
        _serviceBusClient = serviceBusClientFactory.CreateClient(ServiceBusNames.ClientName);
        _accountEmailSettings = accountEmailSettings;
    }

    public string? CurrentEmail { get; set; }

    public bool IsEmailConfirmed { get; set; }

    [TempData]
    public string? StatusMessage { get; set; }

    [BindProperty]
    public InputModel Input { get; set; } = new InputModel();

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound(UserMessages.UnableToLoadUser(_userManager.GetUserId(User)));
        }

        var email = await _userManager.GetEmailAsync(user);
        CurrentEmail = email;
        Input = new InputModel
        {
            NewEmail = email
        };

        IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostChangeEmailAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound(UserMessages.UnableToLoadUser(_userManager.GetUserId(User)));
        }

        var email = await _userManager.GetEmailAsync(user);
        if (!ModelState.IsValid)
        {
            CurrentEmail = email;
            Input = new InputModel
            {
                NewEmail = email
            };

            IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
            return Page();
        }

        if (!IsNullOrWhiteSpace(Input.NewEmail) && !string.Equals(Input.NewEmail, email, StringComparison.Ordinal))
        {
            var userId = await _userManager.GetUserIdAsync(user);
            var code = await _userManager.GenerateChangeEmailTokenAsync(user, Input.NewEmail);
            var input = UTF8.GetBytes(code);
            code = Base64UrlEncode(input);
            var callbackUrl = Url.Page(
                PageRoutes.ConfirmEmailChange,
                pageHandler: null,
                values: new { userId, email = Input.NewEmail, code },
                protocol: Request.Scheme);
            if (IsNullOrWhiteSpace(callbackUrl))
            {
                throw new InvalidOperationException(UserMessages.UnableToBuildConfirmationLink(userId));
            }

            var sbMessage = new ServiceBusMessage(_accountEmailSettings.ConfirmAccountHtml(new Uri(callbackUrl)))
            {
                ReplyTo = _accountEmailSettings.Sender,
                Subject = UserMessages.ConfirmEmailSubject,
                To = Input.NewEmail
            };
            var serviceBusSender = _serviceBusClient.CreateSender(ServiceBusNames.EmailQueueName);
            await serviceBusSender.SendMessageAsync(sbMessage, HttpContext.RequestAborted);
            StatusMessage = EmailChangeLinkSentMessage;
            return RedirectToPage();
        }

        StatusMessage = EmailUnchangedMessage;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostSendVerificationEmailAsync()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null)
        {
            return NotFound(UserMessages.UnableToLoadUser(_userManager.GetUserId(User)));
        }

        var email = await _userManager.GetEmailAsync(user);
        if (!ModelState.IsValid)
        {
            CurrentEmail = email;
            Input = new InputModel
            {
                NewEmail = email
            };

            IsEmailConfirmed = await _userManager.IsEmailConfirmedAsync(user);
            return Page();
        }

        if (IsNullOrWhiteSpace(email))
        {
            StatusMessage = NoEmailToVerifyMessage;
            return RedirectToPage();
        }

        var userId = await _userManager.GetUserIdAsync(user);
        var code = await _userManager.GenerateEmailConfirmationTokenAsync(user);
        var input = UTF8.GetBytes(code);
        code = Base64UrlEncode(input);
        var callbackUrl = Url.Page(
            PageRoutes.ConfirmEmail,
            pageHandler: null,
            values: new { userId, code },
            protocol: Request.Scheme);
        if (IsNullOrWhiteSpace(callbackUrl))
        {
            throw new InvalidOperationException(UserMessages.UnableToBuildConfirmationLink(userId));
        }

        var sbMessage = new ServiceBusMessage(_accountEmailSettings.ConfirmAccountHtml(new Uri(callbackUrl)))
        {
            ReplyTo = _accountEmailSettings.Sender,
            Subject = UserMessages.ConfirmEmailSubject,
            To = email
        };
        var serviceBusSender = _serviceBusClient.CreateSender(ServiceBusNames.EmailQueueName);
        await serviceBusSender.SendMessageAsync(sbMessage, HttpContext.RequestAborted);
        StatusMessage = VerificationEmailSentMessage;
        return RedirectToPage();
    }

    public class InputModel
    {
        [Required]
        [EmailAddress]
        [Display(Name = InputLabels.NewEmail)]
        public string? NewEmail { get; set; }
    }
}
