using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Capture.Logic;

/// <summary>The sales tax returns the computer has filed and kept closed, which it won't take a new expense or revenue into.</summary>
public static class FiledReturns
{
    /// <summary>Whether the date falls inside a filed return that hasn't been opened again, first and last days included.</summary>
    public static bool Covers(PhoneSnapshot? books, DateOnly date) =>
        books?.Figures.SalesTax.Any(r => r.Locked && r.PeriodStart <= date && date <= r.PeriodEnd) == true;
}
