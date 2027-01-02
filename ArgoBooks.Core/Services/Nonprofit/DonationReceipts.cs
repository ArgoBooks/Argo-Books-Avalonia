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

    public static List<ReceiptRow> For(CompanyData data, int year, ITranslationProvider? t = null)
    {
        t ??= DefaultTranslationProvider.Instance;
        var books = data.Nonprofit ?? new NonprofitBooks();
        var rules = NonprofitCountries.For(data);
        var issued = books.Receipts.Where(r => r.GiftYear == year).ToList();
        var covered = issued.Where(r => r.CancelledOn == null).SelectMany(r => r.RevenueIds).ToHashSet();
        var gifts = data.Revenues.Where(r => r.Date.Year == year && r.Gift is { Receipted: true } && r.CustomerId != null).ToList();
        var everyGift = data.Revenues.Where(r => r.Date.Year == year).ToList();

        var rows = new List<ReceiptRow>();
        foreach (var receipt in issued)
        {
            if (data.GetCustomer(receipt.DonorId) is not { } donor)
                continue;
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
            var donorRows = rules.Rows(donor, byDonor.ToList(), t).ToList();
            if (minimum is { } least && donorRows.Sum(r => r.Amount) < least)
                donorRows = donorRows.Select(r => r.State == ReceiptState.NotAllowed ? r : r with { State = ReceiptState.NotRequired, Problem = UnderMinimum(least, t) }).ToList();
            rows.AddRange(donorRows);
        }
        return rows;
    }

    /// <summary>Why a donor whose year's gifts come to less than the setup's minimum gets no receipt.</summary>
    public static ReceiptProblem UnderMinimum(decimal minimum, ITranslationProvider t)
    {
        var amount = minimum.ToString("N2", System.Globalization.CultureInfo.CurrentCulture);
        return new ReceiptProblem(t.Translate("Under the minimum"),
            t.Translate("{0}: the year's gifts are under the minimum"),
            t.Translate("{0} under the minimum"),
            string.Format(t.Translate("The year's gifts are under {0}"), amount));
    }
}
