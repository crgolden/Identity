namespace Identity.Pages.Account.Manage;

using Microsoft.AspNetCore.Mvc.Rendering;

public static class ManageNavPages
{
    public const string Index = "Index";

    public const string Email = "Email";

    public const string ChangePassword = "ChangePassword";

    public const string DownloadPersonalData = "DownloadPersonalData";

    public const string DeletePersonalData = "DeletePersonalData";

    public const string ExternalLogins = "ExternalLogins";

    public const string PersonalData = "PersonalData";

    public const string TwoFactorAuthentication = "TwoFactorAuthentication";

    public const string Passkeys = "Passkeys";

    public const string Grants = "Grants";

    internal const string ActivePageViewDataKey = "ActivePage";

    internal const string ActiveNavClass = "active";

    internal const char WindowsDirectorySeparator = '\\';

    public static string? PageNavClass(ViewContext? viewContext, string page)
    {
        ThrowIfNull(viewContext);

        var activePage = viewContext.ViewData[ActivePageViewDataKey] as string ?? Path.GetFileNameWithoutExtension(viewContext.ActionDescriptor.DisplayName?.Replace(WindowsDirectorySeparator, Path.AltDirectorySeparatorChar));
        return string.Equals(activePage, page, StringComparison.OrdinalIgnoreCase) ? ActiveNavClass : null;
    }
}
