using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

public enum ReceiptState
{
    Issued,
    Ready,

    /// <summary>A Canadian receipt must show the donor's address, so it waits for one.</summary>
    NeedsAddress,

    /// <summary>The donor received more than 80% of the gift's value back, so no receipt may be issued.</summary>
    NotAGift,

    /// <summary>A US donor whose every gift was under $250 with nothing received back, who needs no written acknowledgment.</summary>
    NotRequired
}

/// <summary>One receipt on the Donation receipts page: issued already, or what the next issue would print.</summary>
public sealed record ReceiptRow(
    Customer Donor,
    DonationReceiptKind Kind,
    IReadOnlyList<Revenue> Gifts,
    decimal Amount,
    decimal Advantage,
    decimal Eligible,
    DonationReceipt? Receipt,
    ReceiptState State,
    bool HasQuidProQuo = false);

/// <summary>Which gifts need a receipt or acknowledgment, and the amount each may claim, under the rules of the country the nonprofit is registered in.</summary>
public static class DonationReceipts
{
    /// <summary>The CRA's de minimis threshold: an advantage worth no more than the lesser of $75 and 10% of the gift is left off the receipt.</summary>
    public static decimal CraDeMinimis(decimal gift) => Math.Min(75m, gift * 0.10m);

    /// <summary>What a Canadian receipt may show as the eligible amount, or null when the advantage is over 80% of the gift and no receipt may be issued.</summary>
    public static decimal? CraEligible(decimal gift, decimal advantage) =>
        advantage <= CraDeMinimis(gift) ? gift
        : advantage > gift * 0.8m ? null
        : gift - advantage;

    /// <summary>The IRS's 2026 insubstantial benefit limits (Rev. Proc. 2025-32 section 4.33): a benefit within them is left off the acknowledgment.</summary>
    public static bool IrsInsubstantial(decimal payment, decimal benefit) =>
        benefit <= Math.Min(payment * 0.02m, 139m) || (payment >= 69.50m && benefit <= 13.90m);

    /// <summary>A US payment over $75 that bought goods or services needs a disclosure statement, whatever else the donor gave.</summary>
    public static bool IrsNeedsDisclosure(decimal payment, decimal benefit) => payment > 75m && benefit > 0 && !IrsInsubstantial(payment, benefit);

    public static bool HasAddress(Customer donor) =>
        !string.IsNullOrWhiteSpace(donor.Address.Street) && !string.IsNullOrWhiteSpace(donor.Address.City)
        && !string.IsNullOrWhiteSpace(donor.Address.ZipCode);

    public static List<ReceiptRow> For(CompanyData data, int year)
    {
        var books = data.Nonprofit ?? new NonprofitBooks();
        var country = NonprofitPack.CountryOf(data.Settings.Company.Country);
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
            rows.AddRange(country == NonprofitCountry.UnitedStates ? Acknowledgment(donor, byDonor.ToList()) : CraReceipts(donor, byDonor.ToList()));
        }
        return rows;
    }

    private static IEnumerable<ReceiptRow> CraReceipts(Customer donor, List<Revenue> gifts)
    {
        var state = HasAddress(donor) ? ReceiptState.Ready : ReceiptState.NeedsAddress;
        foreach (var gift in gifts.Where(g => g.Gift!.AdvantageAmount > 0 || g.Gift.IsNonCash))
        {
            var amount = NonprofitLedger.AmountOf(gift);
            var eligible = CraEligible(amount, gift.Gift!.AdvantageAmount);
            var advantage = eligible is { } e ? amount - e : gift.Gift.AdvantageAmount;
            yield return new ReceiptRow(donor, gift.Gift.IsNonCash ? DonationReceiptKind.NonCash : DonationReceiptKind.Single, [gift],
                amount, advantage, eligible ?? 0, null, eligible == null ? ReceiptState.NotAGift : state, advantage > 0);
        }

        var cash = gifts.Where(g => g.Gift!.AdvantageAmount == 0 && !g.Gift.IsNonCash).ToList();
        if (cash.Count == 0)
            yield break;
        var total = cash.Sum(NonprofitLedger.AmountOf);
        yield return new ReceiptRow(donor, cash.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, cash, total, 0, total, null, state);
    }

    private static IEnumerable<ReceiptRow> Acknowledgment(Customer donor, List<Revenue> gifts)
    {
        decimal amount = 0, benefits = 0;
        var needed = false;
        var disclosure = false;
        foreach (var gift in gifts)
        {
            var payment = NonprofitLedger.AmountOf(gift);
            var benefit = IrsInsubstantial(payment, gift.Gift!.AdvantageAmount) ? 0 : gift.Gift.AdvantageAmount;
            amount += payment;
            benefits += benefit;
            needed |= payment - benefit >= 250m;
            disclosure |= IrsNeedsDisclosure(payment, gift.Gift.AdvantageAmount);
        }
        var state = needed || disclosure ? ReceiptState.Ready : ReceiptState.NotRequired;
        yield return new ReceiptRow(donor, gifts.Count == 1 ? DonationReceiptKind.Single : DonationReceiptKind.Annual, gifts,
            amount, benefits, amount - benefits, null, state, disclosure);
    }
}
