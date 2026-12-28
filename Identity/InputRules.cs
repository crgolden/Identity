namespace Identity;

internal static class InputRules
{
    internal const int ShortestAuthenticatorCode = 6;

    internal const int LongestAuthenticatorCode = 7;

    internal const int ShortestPassword = 6;

    internal const int LongestPassword = 100;

    internal const string LengthMessage = "The {0} must be at least {2} and at max {1} characters long.";

    internal const string PasswordsDifferMessage = "The password and confirmation password do not match.";

    internal const string NewPasswordsDifferMessage = "The new password and confirmation password do not match.";
}
