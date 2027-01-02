using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>The gifts a donor's receipts cover in a country whose donors claim by a tax year that isn't the calendar year the page shows.</summary>
internal static class TaxYearGifts
{
    /// <summary>
    /// The donor's open gifts on the page, then their open gifts of money with nothing given back from the same tax years in other calendar years,
    /// since a gift of property or one with a benefit gets its own receipt on its own page. Page gifts come first, since a receipt lists under its first gift's year.
    /// </summary>
    public static List<Revenue> Open(Customer donor, IReadOnlyList<Revenue> gifts, NonprofitLedger ledger, Func<DateTime, DateTime> yearStart)
    {
        var covered = ledger.Books.Receipts.Where(r => r.CancelledOn == null).SelectMany(r => r.RevenueIds).ToHashSet();
        var mine = gifts.Where(g => !covered.Contains(g.Id)).OrderBy(g => g.Date).ThenBy(g => g.Id, StringComparer.Ordinal).ToList();
        var years = mine.Select(g => yearStart(g.Date)).ToHashSet();
        var ids = mine.Select(g => g.Id).ToHashSet();
        var others = ledger.Data.Revenues
            .Where(r => !ids.Contains(r.Id) && r.CustomerId == donor.Id && r.Gift is { Receipted: true, IsNonCash: false, AdvantageAmount: 0 } && years.Contains(yearStart(r.Date))
                        && !covered.Contains(r.Id) && NonprofitLedger.IsCollected(r) && ledger.RefundedShare(r) < 1)
            .OrderBy(g => g.Date).ThenBy(g => g.Id, StringComparer.Ordinal);
        return [.. mine.Concat(others)];
    }

    /// <summary>The rows of a tax year whose gifts from the donor come to less than the setup's minimum, marked as needing no receipt, as the receipts page does for a calendar year.</summary>
    public static IEnumerable<ReceiptRow> UnderMinimum(Customer donor, IEnumerable<ReceiptRow> rows, NonprofitLedger ledger, Func<DateTime, DateTime> yearStart,
        ITranslationProvider t)
    {
        if (ledger.Data.Settings.Company.Nonprofit?.MinimumToReceipt is not { } least)
            return rows;
        var given = ledger.Data.Revenues
            .Where(r => r.CustomerId == donor.Id && r.Gift is { Receipted: true } && NonprofitLedger.IsCollected(r) && ledger.RefundedShare(r) < 1)
            .GroupBy(r => yearStart(r.Date))
            .ToDictionary(y => y.Key, y => y.Select(ledger.GiftValue).ToList());
        var problem = DonationReceipts.UnderMinimum(least, amount => CurrencyInfo.FormatAmount(amount, ledger.Currency), t);
        bool Under(ReceiptRow row) =>
            row.Gifts.Count > 0 && given.TryGetValue(yearStart(row.Gifts[0].Date), out var values) && values.All(v => v != null) && values.Sum() < least;
        return rows.Select(r => r.State != ReceiptState.NotAllowed && Under(r) ? r with { State = ReceiptState.NotRequired, Problem = problem } : r);
    }

    /// <summary>Every gift a receipt covers, in date order, including those from another calendar year than the page it is listed on.</summary>
    public static List<Revenue> OnReceipt(ReceiptPrint print)
    {
        var ids = print.Receipt.RevenueIds.ToHashSet();
        var gifts = print.Data.Revenues.Where(r => ids.Contains(r.Id)).ToList();
        return [.. (gifts.Count > 0 ? gifts : print.Gifts).OrderBy(g => g.Date)];
    }
}
