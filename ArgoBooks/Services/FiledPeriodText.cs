using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Tracking;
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
            ? TooltipFor(filing)
            : null;

    /// <summary>Why an invoice can't be deleted, or null when neither its sale nor its refunds are in a filed period.</summary>
    public static string? InvoiceTooltip(CompanyData? data, Invoice invoice) =>
        data != null && FiledPeriodLock.InvoiceDeleteLockingFiling(data, invoice) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why a return can't be changed, or null when none of its dates is in a filed period.</summary>
    public static string? ReturnTooltip(CompanyData? data, Return ret) =>
        data != null && FiledPeriodLock.ReturnLockingFiling(data, ret) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why the latest return of a sale or purchase can't be undone, or null when its refund isn't in a filed period.</summary>
    public static string? UndoReturnTooltip(CompanyData? data, string transactionId) =>
        data != null && TransactionReturns.LatestFor(data, transactionId) is { } latest ? ReturnTooltip(data, latest) : null;

    /// <summary>Why a loss can't be undone, or null when no filed return counted the tax it took back.</summary>
    public static string? LossTooltip(CompanyData? data, LostDamaged loss) =>
        data != null && FiledPeriodLock.LossLockingFiling(data, loss) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why a purchase's losses can't be undone, or null when no filed return counted the tax any of them took back.</summary>
    public static string? UndoLostTooltip(CompanyData? data, string purchaseId) =>
        data != null && FiledPeriodLock.PurchaseLossesLockingFiling(data, purchaseId) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why a loan entry can't be deleted, or null when its interest expense isn't in a filed period.</summary>
    public static string? LoanEntryTooltip(CompanyData? data, LoanEntry entry) =>
        data != null && FiledPeriodLock.LoanEntryLockingFiling(data, entry) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why a loan can't be deleted, or null when none of its interest expenses is in a filed period.</summary>
    public static string? LoanTooltip(CompanyData? data, Loan loan) =>
        data != null && FiledPeriodLock.LoanLockingFiling(data, loan) is { } filing ? TooltipFor(filing) : null;

    /// <summary>Why a sale or purchase can't be deleted: its own date wins, then the refund of any of its returns; null when neither is filed.</summary>
    public static string? DeleteTooltip(CompanyData? data, string transactionId, DateTime date) =>
        Tooltip(data, date)
        ?? (data != null && FiledPeriodLock.TransactionReturnsLockingFiling(data, transactionId) is { } filing ? TooltipFor(filing) : null);

    private static string TooltipFor(SalesTaxFiling filing) =>
        "This is in your filed {0} return. Unlock it on the Sales Tax page to change it.".TranslateFormat(NameOf(filing));

    /// <summary>What a date field says when its date is in a filed period, or null when it isn't.</summary>
    public static string? FormError(CompanyData? data, DateTimeOffset? date) =>
        data != null && date is { } picked && FiledPeriodLock.LockingFiling(data, picked.DateTime) is { } filing
            ? "{0} is filed. Pick a date after {1}, or unlock it on the Sales Tax page.".TranslateFormat(NameOf(filing), DateFormatService.Format(FiledPeriodLock.LockedRunEnd(data, filing)))
            : null;

    /// <summary>What the user is told when a change to a filed period is put back.</summary>
    public static string GuardMessage(SalesTaxFiling filing) =>
        "That change was put back because it's in your filed {0} return. Unlock it on the Sales Tax page to change it.".TranslateFormat(NameOf(filing));
}
