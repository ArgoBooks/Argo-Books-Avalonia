using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>One gift a Gift Aid claim can include, with the tax it reclaims.</summary>
public sealed record GiftAidDonation(Revenue Revenue, Customer Donor, decimal Amount)
{
    public decimal Tax => GiftAid.TaxOn(Amount);
}

/// <summary>Why a donor's gifts can't be claimed yet.</summary>
public enum GiftAidBlock
{
    None,
    NoDeclaration,

    /// <summary>An oral declaration has no effect until its written confirmation is sent.</summary>
    AwaitingConfirmation,

    /// <summary>HMRC's schedule needs a UK donor's house name or number and postcode.</summary>
    NeedsAddress
}

/// <summary>HMRC's Gift Aid rules: which gifts a declaration covers, the benefits a donor may receive, and what a claim reclaims.</summary>
public static class GiftAid
{
    /// <summary>A claim reclaims basic rate tax, 25p for every £1 given.</summary>
    public const decimal TaxRate = 0.25m;

    /// <summary>The most donations one schedule may list; a claim for more is split over several.</summary>
    public const int ScheduleRows = 1000;

    /// <summary>The days after an oral declaration's written confirmation in which the donor may cancel it as if it had never been made.</summary>
    public const int CoolingOffDays = 30;

    public static decimal TaxOn(decimal donation) => Math.Round(donation * TaxRate, 2, MidpointRounding.AwayFromZero);

    /// <summary>The most a donor may receive back for a gift and still have it Gift Aided: 25% of the first £100 and 5% of the rest, up to £2,500.</summary>
    public static decimal BenefitLimit(decimal donation) =>
        Math.Min(2500m, donation <= 100m ? donation * 0.25m : 25m + (donation - 100m) * 0.05m);

    /// <summary>A written declaration counts from the day it is made; an oral one only once its confirmation is sent.</summary>
    public static bool IsEffective(GiftAidDeclaration declaration) => !declaration.IsOral || declaration.ConfirmationSentOn != null;

    /// <summary>Whether the donor cancelled an oral declaration within 30 days of its confirmation, which undoes it entirely.</summary>
    public static bool CancelledAsIfNeverMade(GiftAidDeclaration declaration) =>
        declaration is { IsOral: true, ConfirmationSentOn: { } sent, CancelledOn: { } cancelled } && cancelled.Date <= sent.Date.AddDays(CoolingOffDays);

    /// <summary>Whether a declaration covers a gift: one for all gifts covers the four years before it and everything after, until the day it is cancelled.</summary>
    public static bool Covers(GiftAidDeclaration declaration, Revenue gift)
    {
        if (declaration.DonorId != gift.CustomerId || !IsEffective(declaration) || CancelledAsIfNeverMade(declaration))
            return false;
        if (declaration.CancelledOn is { } cancelled && gift.Date.Date >= cancelled.Date)
            return false;
        return declaration.CoversAll
            ? gift.Date.Date >= declaration.MadeOn.Date.AddYears(-4)
            : declaration.RevenueId == gift.Id;
    }

    /// <summary>A gift of money on which the donor received no more than the benefit limit back.</summary>
    public static bool IsQualifying(Revenue gift) =>
        gift is { Gift: { IsNonCash: false } details, CustomerId: not null }
        && details.AdvantageAmount <= BenefitLimit(NonprofitLedger.AmountOf(gift));

    /// <summary>The donor's declaration in force today, or the latest one when none is.</summary>
    public static GiftAidDeclaration? CurrentDeclaration(NonprofitBooks books, string donorId, DateTime today) =>
        books.GiftAidDeclarations
            .Where(d => d.DonorId == donorId)
            .OrderByDescending(d => d.CancelledOn == null || d.CancelledOn.Value.Date > today.Date)
            .ThenByDescending(d => d.MadeOn)
            .FirstOrDefault();

    public static HashSet<string> Claimed(NonprofitBooks books) => books.GiftAidClaims.SelectMany(c => c.RevenueIds).ToHashSet();

    /// <summary>The qualifying gifts up to a day that a declaration covers and no claim has included yet, oldest first.</summary>
    public static List<GiftAidDonation> Unclaimed(CompanyData data, DateTime upTo)
    {
        var books = data.Nonprofit ?? new NonprofitBooks();
        var claimed = Claimed(books);
        var donations = new List<GiftAidDonation>();
        foreach (var gift in data.Revenues.Where(r => r.Date.Date <= upTo.Date && IsQualifying(r) && !claimed.Contains(r.Id)).OrderBy(r => r.Date))
        {
            if (data.GetCustomer(gift.CustomerId!) is not { } donor || !books.GiftAidDeclarations.Any(d => Covers(d, gift)))
                continue;
            donations.Add(new GiftAidDonation(gift, donor, NonprofitLedger.AmountOf(gift)));
        }
        return donations;
    }

    /// <summary>Why a donor's gifts can't go on a claim, or None when they can.</summary>
    public static GiftAidBlock BlockFor(NonprofitBooks books, Customer donor, DateTime today)
    {
        var declaration = CurrentDeclaration(books, donor.Id, today);
        if (declaration == null || declaration.CancelledOn is { } cancelled && cancelled.Date <= today.Date)
            return GiftAidBlock.NoDeclaration;
        if (!IsEffective(declaration))
            return GiftAidBlock.AwaitingConfirmation;
        return GiftAidSchedule.HasScheduleAddress(donor) ? GiftAidBlock.None : GiftAidBlock.NeedsAddress;
    }

    /// <summary>Records a claim for the gifts a schedule listed, so none is claimed twice.</summary>
    public static GiftAidClaim Record(NonprofitBooks books, IReadOnlyList<GiftAidDonation> donations, DateTime on)
    {
        var claim = new GiftAidClaim
        {
            MadeOn = on,
            RevenueIds = donations.Select(d => d.Revenue.Id).ToList(),
            Donations = donations.Sum(d => d.Amount)
        };
        books.GiftAidClaims.Add(claim);
        return claim;
    }
}
