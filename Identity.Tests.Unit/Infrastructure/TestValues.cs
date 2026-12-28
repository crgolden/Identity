namespace Identity.Tests.Unit.Infrastructure;

using static Shared.Testing.Generated;

internal static class TestValues
{
    internal const int SavedRowCount = 1;
    internal const int FirstRowIndex = 0;
    internal const int RowIndexBeforeTheFirst = -1;
    internal const int DaysBetweenExpiries = 1;
    internal const int FastestHashIterationCount = 1;
    internal const uint NeverUsedSignCount = 0;
    internal const long NothingEmitted = 0;
    internal const long SingleEmission = 1;

    internal static global::Identity.Pages.Account.AccountEmailSettings NewAccountEmailSettings() =>
        new(NewEmailAddress(), NewSingleArgumentFormat(), NewSingleArgumentFormat());

    internal static TelemetryOptions NewTelemetryOptions() =>
        new(NewDescription(), NewDescription(), NewDescription(), NewDescription(), NewDescription(), NewDescription(), NewDescription(), NewDescription());
}
