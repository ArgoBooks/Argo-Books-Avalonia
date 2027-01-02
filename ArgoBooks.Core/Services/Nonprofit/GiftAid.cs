using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>One gift a Gift Aid claim can include, at the amount in pence its schedule row lists.</summary>
public sealed record GiftAidDonation(Revenue Revenue, Customer Donor, decimal Amount);

/// <summary>Why a donor's gifts can't be claimed yet.</summary>
public enum GiftAidBlock
{
    None,
    NoDeclaration,

    /// <summary>An oral declaration has no effect until its written confirmation is sent.</summary>
    AwaitingConfirmation,

    /// <summary>The declaration was cancelled: the gifts it covered before then can still be claimed, later ones need a new declaration.</summary>
    Cancelled,

    /// <summary>HMRC's schedule needs a UK donor's house name or number and postcode.</summary>
    NeedsAddress
}

/// <summary>A donor on the Gift Aid page: their declaration, what stops a claim, and the gifts a claim could include with their total.</summary>
public sealed record GiftAidDonorRow(Customer Donor, GiftAidDeclaration? Declaration, GiftAidBlock Block, IReadOnlyList<Revenue> Gifts, decimal Donations)
{
    public decimal Tax => GiftAid.TaxOn(Donations);

    /// <summary>Whether a claim can include the donor's gifts now.</summary>
    public bool IsClaimable => Block is GiftAidBlock.None or GiftAidBlock.Cancelled && Gifts.Count > 0;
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

    /// <summary>What a claim reclaims: a quarter of its donations added up, as HMRC works it out from the schedule's total.</summary>
    public static decimal TaxOn(IEnumerable<GiftAidDonation> donations) => TaxOn(donations.Sum(d => d.Amount));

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

    /// <summary>A gift of money the donor has paid and not had back, on which they received no more than the benefit limit.</summary>
    public static bool IsQualifying(Revenue gift, NonprofitLedger ledger) =>
        gift is { Gift.IsNonCash: false, CustomerId: not null } && NonprofitLedger.IsCollected(gift)
        && ledger.GiftValue(gift) is { } value && value > 0 && ledger.AdvantageOf(gift) <= BenefitLimit(value);

    /// <summary>A gift's amount in pounds and pence, as the schedule lists it.</summary>
    public static decimal AmountOf(Revenue gift, NonprofitLedger ledger) => Math.Round(ledger.GiftAmount(gift), 2, MidpointRounding.AwayFromZero);

    /// <summary>The donor's declaration in force today, or the latest one when none is.</summary>
    public static GiftAidDeclaration? CurrentDeclaration(NonprofitBooks books, string donorId, DateTime today) =>
        books.GiftAidDeclarations
            .Where(d => d.DonorId == donorId)
            .OrderByDescending(d => d.CancelledOn == null || d.CancelledOn.Value.Date > today.Date)
            .ThenByDescending(d => d.MadeOn)
            .FirstOrDefault();

    public static HashSet<string> Claimed(NonprofitBooks books) => books.GiftAidClaims.SelectMany(c => c.RevenueIds).ToHashSet();

    /// <summary>The first day of the UK tax year a day falls in, which starts on 6 April.</summary>
    public static DateTime TaxYearStart(DateTime day) =>
        day.Date >= new DateTime(day.Year, 4, 6) ? new DateTime(day.Year, 4, 6) : new DateTime(day.Year - 1, 4, 6);

    /// <summary>The last day a gift can be claimed: four years after the end of the tax year it was given in.</summary>
    public static DateTime ClaimDeadline(DateTime gift) => TaxYearStart(gift).AddYears(5).AddDays(-1);

    /// <summary>Every donor with a declaration or a gift that could still be claimed, with the gifts a claim would include once nothing blocks it.</summary>
    public static List<GiftAidDonorRow> Donors(CompanyData data, DateTime today)
    {
        var ledger = new NonprofitLedger(data);
        var books = ledger.Books;
        var claimed = Claimed(books);
        var open = data.Revenues
            .Where(r => r.Date.Date <= today.Date && IsQualifying(r, ledger) && !claimed.Contains(r.Id) && ClaimDeadline(r.Date) >= today.Date)
            .GroupBy(r => r.CustomerId!)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.Date).ToList());
        var donorIds = open.Keys.Concat(books.GiftAidDeclarations.Select(d => d.DonorId)).Distinct();

        var rows = new List<GiftAidDonorRow>();
        foreach (var id in donorIds)
        {
            if (data.GetCustomer(id) is not { } donor)
                continue;
            var block = BlockFor(books, donor, today);
            var gifts = open.TryGetValue(id, out var list) ? list : [];
            // A donor who can be claimed for lists only the gifts a declaration covers; the rest show what a new declaration would bring in.
            if (block is GiftAidBlock.None or GiftAidBlock.NeedsAddress or GiftAidBlock.Cancelled)
                gifts = gifts.Where(g => books.GiftAidDeclarations.Any(d => Covers(d, g))).ToList();
            if (block == GiftAidBlock.Cancelled && gifts.Count > 0 && !GiftAidSchedule.HasScheduleAddress(donor))
                block = GiftAidBlock.NeedsAddress;
            rows.Add(new GiftAidDonorRow(donor, CurrentDeclaration(books, id, today), block, gifts, gifts.Sum(g => AmountOf(g, ledger))));
        }
        return rows;
    }

    /// <summary>The qualifying gifts up to a day that a declaration covers, no claim has included yet and can still be claimed today, oldest first.</summary>
    public static List<GiftAidDonation> Unclaimed(CompanyData data, DateTime upTo, DateTime? today = null)
    {
        var ledger = new NonprofitLedger(data);
        var books = ledger.Books;
        var claimed = Claimed(books);
        var now = (today ?? NonprofitPack.Today).Date;
        var donations = new List<GiftAidDonation>();
        foreach (var gift in data.Revenues.Where(r => r.Date.Date <= upTo.Date && IsQualifying(r, ledger) && !claimed.Contains(r.Id) && ClaimDeadline(r.Date) >= now)
                     .OrderBy(r => r.Date))
        {
            if (data.GetCustomer(gift.CustomerId!) is not { } donor || !books.GiftAidDeclarations.Any(d => Covers(d, gift)))
                continue;
            donations.Add(new GiftAidDonation(gift, donor, AmountOf(gift, ledger)));
        }
        return donations;
    }

    /// <summary>Why a donor's gifts can't go on a claim, or None when they can.</summary>
    public static GiftAidBlock BlockFor(NonprofitBooks books, Customer donor, DateTime today)
    {
        var declaration = CurrentDeclaration(books, donor.Id, today);
        if (declaration == null)
            return GiftAidBlock.NoDeclaration;
        if (declaration.CancelledOn is { } cancelled && cancelled.Date <= today.Date)
            return CancelledAsIfNeverMade(declaration) ? GiftAidBlock.NoDeclaration : GiftAidBlock.Cancelled;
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
