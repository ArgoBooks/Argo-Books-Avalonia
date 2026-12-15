using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The words shown when a filed sales tax return locks a record or a date.</summary>
public static class FiledPeriodText
{
    private static string NameOf(SalesTaxFiling filing) =>
        SalesTaxPeriods.NameOf(new SalesTaxPeriods.Period(filing.PeriodStart, filing.PeriodEnd, filing.DueDate), filing.Frequency);

    /// <summary>Why a record dated <paramref name="date"/> can't be changed, or null when it can.</summary>
    public static string? Tooltip(CompanyData? data, DateTime date) =>
        data != null && FiledPeriodLock.LockingFiling(data, date) is { } filing
            ? "This is in your filed {0} return. Unlock it on the Sales Tax page to change it.".TranslateFormat(NameOf(filing))
            : null;

    /// <summary>What a date field says when its date is in a filed period, or null when it isn't.</summary>
    public static string? FormError(CompanyData? data, DateTimeOffset? date) =>
        data != null && date is { } picked && FiledPeriodLock.LockingFiling(data, picked.DateTime) is { } filing
            ? "{0} is filed. Pick a date after {1}, or unlock it on the Sales Tax page.".TranslateFormat(NameOf(filing), DateFormatService.Format(filing.PeriodEnd))
            : null;

    /// <summary>What the user is told when a change to a filed period is put back.</summary>
    public static string GuardMessage(SalesTaxFiling filing) =>
        "That change was put back because it's in your filed {0} return. Unlock it on the Sales Tax page to change it.".TranslateFormat(NameOf(filing));
}
