using ArgoBooks.Core.Data;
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
    NotRequired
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

    public static List<ReceiptRow> For(CompanyData data, int year, ITranslationProvider? t = null)
    {
        t ??= DefaultTranslationProvider.Instance;
        var books = data.Nonprofit ?? new NonprofitBooks();
        var rules = NonprofitCountries.For(data);
        var issued = books.Receipts.Where(r => r.GiftYear == year && r.CancelledOn == null).ToList();
        var covered = issued.SelectMany(r => r.RevenueIds).ToHashSet();
        var gifts = data.Revenues.Where(r => r.Date.Year == year && r.Gift is { Receipted: true } && r.CustomerId != null).ToList();

        var rows = new List<ReceiptRow>();
        foreach (var receipt in issued)
        {
            if (data.GetCustomer(receipt.DonorId) is not { } donor)
                continue;
            var itsGifts = gifts.Where(g => receipt.RevenueIds.Contains(g.Id)).ToList();
            rows.Add(new ReceiptRow(donor, receipt.Kind, itsGifts, receipt.GiftAmount, receipt.AdvantageAmount, receipt.EligibleAmount,
                receipt, ReceiptState.Issued, receipt.AdvantageAmount > 0));
        }

        foreach (var byDonor in gifts.Where(g => !covered.Contains(g.Id)).GroupBy(g => g.CustomerId!))
        {
            if (data.GetCustomer(byDonor.Key) is not { } donor)
                continue;
            rows.AddRange(rules.Rows(donor, byDonor.ToList(), t));
        }
        return rows;
    }
}
