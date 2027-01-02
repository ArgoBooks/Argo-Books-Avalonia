using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

public enum ReceiptState
{
    Issued,
    Ready,

    /// <summary>A detail the document must print is missing, such as the donor's address, so it waits until someone adds it.</summary>
    MissingDetail,

    /// <summary>No document may ever be issued for it, such as a Canadian gift whose advantage is over 80% of its value.</summary>
    NotAllowed,

    /// <summary>The donor needs no document, such as a US donor whose every gift was under $250 with nothing received back.</summary>
    NotRequired,

    /// <summary>Issued and later cancelled; it keeps its number, and its gifts show again for the receipt that replaces it.</summary>
    Cancelled
}

/// <summary>One receipt on the Donation receipts page: issued already, or what the next issue would print, with why it can't go out yet when it can't.</summary>
public sealed record ReceiptRow(
    Customer Donor,
    DonationReceiptKind Kind,
    IReadOnlyList<Revenue> Gifts,
    decimal Amount,
    decimal Advantage,
    decimal Eligible,
    DonationReceipt? Receipt,
    ReceiptState State,
    bool HasQuidProQuo = false,
    ReceiptProblem? Problem = null)
{
    public bool NeedsAttention => State is ReceiptState.MissingDetail or ReceiptState.NotAllowed;
}

/// <summary>Which gifts need a receipt or acknowledgment, and the amount each may claim, under the rules of the country the nonprofit is registered in.</summary>
public static class DonationReceipts
{
    public static bool HasAddress(Customer donor) =>
        !string.IsNullOrWhiteSpace(donor.Address.Street) && !string.IsNullOrWhiteSpace(donor.Address.City)
        && !string.IsNullOrWhiteSpace(donor.Address.ZipCode);

    /// <summary>
    /// Every receipt of a year: those issued, and what the next issue would print for the gifts the donors have paid and not had back.
    /// <paramref name="money"/> writes an amount in the lines that name one, in the company's currency unless given.
    /// </summary>
    public static List<ReceiptRow> For(CompanyData data, int year, ITranslationProvider? t = null, Func<decimal, string>? money = null)
    {
        t ??= DefaultTranslationProvider.Instance;
        var ledger = new NonprofitLedger(data);
        money ??= amount => CurrencyInfo.FormatAmount(amount, ledger.Currency);
        var books = ledger.Books;
        var rules = NonprofitCountries.For(data);
        var issued = books.Receipts.Where(r => r.GiftYear == year).ToList();
        var covered = issued.Where(r => r.CancelledOn == null).SelectMany(r => r.RevenueIds).ToHashSet();
        var everyGift = data.Revenues.Where(r => r.Date.Year == year).ToList();
        var gifts = everyGift.Where(r => r.Gift is { Receipted: true } && r.CustomerId != null && NonprofitLedger.IsCollected(r) && ledger.RefundedShare(r) < 1)
            .ToList();

        var rows = new List<ReceiptRow>();
        foreach (var receipt in issued)
        {
            var donor = data.GetCustomer(receipt.DonorId) ?? new Customer { Id = receipt.DonorId, Name = receipt.DonorName ?? receipt.DonorId };
            // An issued receipt still lists its gifts when one has since been changed so it no longer counts as receipted.
            var itsGifts = everyGift.Where(g => receipt.RevenueIds.Contains(g.Id)).ToList();
            rows.Add(new ReceiptRow(donor, receipt.Kind, itsGifts, receipt.GiftAmount, receipt.AdvantageAmount, receipt.EligibleAmount,
                receipt, receipt.CancelledOn == null ? ReceiptState.Issued : ReceiptState.Cancelled, receipt.AdvantageAmount > 0));
        }

        var minimum = rules.Sections.MinimumGift ? data.Settings.Company.Nonprofit?.MinimumToReceipt : null;
        foreach (var byDonor in gifts.Where(g => !covered.Contains(g.Id)).GroupBy(g => g.CustomerId!))
        {
            if (data.GetCustomer(byDonor.Key) is not { } donor)
                continue;
            var open = byDonor.ToList();
            if (open.Any(g => ledger.GiftValue(g) == null))
            {
                rows.Add(new ReceiptRow(donor, open.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, open, open.Sum(ledger.GiftAmount), 0, 0,
                    null, ReceiptState.MissingDetail, Problem: WaitingForRate(t)));
                continue;
            }
            var donorRows = rules.Rows(donor, open, ledger, t).ToList();
            if (minimum is { } least && gifts.Where(g => g.CustomerId == donor.Id).Sum(ledger.GiftAmount) < least)
                donorRows = donorRows.Select(r => r.State == ReceiptState.NotAllowed ? r : r with { State = ReceiptState.NotRequired, Problem = UnderMinimum(least, money, t) })
                    .ToList();
            rows.AddRange(donorRows);
        }
        return rows;
    }

    /// <summary>Why a donor whose gifts for the whole year come to less than the setup's minimum gets no receipt.</summary>
    public static ReceiptProblem UnderMinimum(decimal minimum, Func<decimal, string> money, ITranslationProvider t) =>
        new(t.Translate("Under the minimum"),
            t.Translate("{0}: the year's gifts are under the minimum"),
            t.Translate("{0} under the minimum"),
            string.Format(t.Translate("The year's gifts are under {0}"), money(minimum)));

    /// <summary>Why a donor with a gift in another currency waits until that day's exchange rate has been fetched.</summary>
    public static ReceiptProblem WaitingForRate(ITranslationProvider t) =>
        new(t.Translate("Waiting for a rate"),
            t.Translate("{0}: a gift in another currency is waiting for its exchange rate"),
            t.Translate("{0} waiting for an exchange rate"),
            t.Translate("A gift in another currency is waiting for its exchange rate"));
}
