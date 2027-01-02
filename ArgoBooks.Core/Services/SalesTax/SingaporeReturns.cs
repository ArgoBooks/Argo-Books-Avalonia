using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>
/// How one filed GST F5 stands against the books: the return as it should read now, less what later returns already put right,
/// the error left against what was filed, and the first return still to file, which takes the error when it is small enough.
/// </summary>
public sealed record SingaporeFiledCheck(
    SalesTaxFiling Filing,
    SalesTaxPeriods.Period Period,
    SalesTaxForm Now,
    IReadOnlyList<FiledCorrection> FixedLater,
    SingaporeCorrection Correction,
    SalesTaxPeriods.Period? Into)
{
    /// <summary>True when the error goes into a later GST F5 rather than a GST F7.</summary>
    public bool IsCarried => Correction is { HasError: true, NeedsF7: false } && Into != null;

    public FiledCorrection AsCarried() => new()
    {
        FilingId = Filing.Id,
        PeriodStart = Filing.PeriodStart,
        PeriodEnd = Filing.PeriodEnd,
        Boxes = new Dictionary<string, decimal>(Correction.BoxChanges, StringComparer.Ordinal)
    };
}

/// <summary>Every filed GST F5 of a registration checked against the books, and the errors each return still to file puts right.</summary>
public sealed class SingaporeReturnPlan(IReadOnlyList<SingaporeFiledCheck> filed)
{
    public IReadOnlyList<SingaporeFiledCheck> Filed { get; } = filed;

    public SingaporeFiledCheck? For(SalesTaxFiling filing) => Filed.FirstOrDefault(c => ReferenceEquals(c.Filing, filing) || c.Filing.Id == filing.Id);

    public SingaporeFiledCheck? For(SalesTaxPeriods.Period period) => Filed.FirstOrDefault(c => c.Period.Start == period.Start && c.Period.End == period.End);

    /// <summary>The corrections a period's GST F5 carries: what its filed return carried, or for a period still to file, the earlier errors that go into it.</summary>
    public IReadOnlyList<FiledCorrection> CarriedInto(SalesTaxPeriods.Period period)
    {
        if (For(period) is { } filedHere)
            return filedHere.Filing.Corrections ?? [];
        return Filed.Where(c => c.IsCarried && c.Into!.Start == period.Start).Select(c => c.AsCarried()).ToList();
    }

    /// <summary>The filed returns whose errors a GST F7 has to put right.</summary>
    public IEnumerable<SingaporeFiledCheck> NeedingF7 => Filed.Where(c => c.Correction.NeedsF7);
}

/// <summary>Singapore's GST F5 with the corrections it carries, worked out once for the Sales Tax page, the F5 and F7 window, due dates and filing.</summary>
public static class SingaporeReturns
{
    public static bool Applies(TaxRegistration reg) => SalesTaxForms.KindFor(reg) == SalesTaxFormKind.SingaporeGstF5;

    public static SingaporeReturnPlan Plan(CompanyData data, TaxRegistration reg, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        List<SalesTaxFiling> filings = SalesTaxPeriods.FilingsOf(data, reg).OrderBy(f => f.PeriodStart).ToList();
        var checks = new List<SingaporeFiledCheck>();
        foreach (SalesTaxFiling filing in filings)
        {
            var period = new SalesTaxPeriods.Period(filing.PeriodStart, filing.PeriodEnd, filing.DueDate);
            // What later returns already put right stays with them, so the period's own return, and any GST F7 for it, leaves it out.
            List<FiledCorrection> fixedLater = filings
                .Where(f => !ReferenceEquals(f, filing))
                .SelectMany(f => f.Corrections ?? [])
                .Where(c => c.FilingId == filing.Id)
                .ToList();
            SalesTaxForm now = SalesTaxForms.Singapore(SalesTaxFormBooks.For(data, reg, period, rules), filing.Corrections ?? [], fixedLater);
            SingaporeCorrection correction = SalesTaxForms.SingaporeCorrectionFor(now, filing.CorrectedOwed ?? filing.Amount, filing.CorrectedBoxes ?? filing.Boxes);
            checks.Add(new SingaporeFiledCheck(filing, period, now, fixedLater, correction,
                correction.HasError ? NextToFile(data, reg, filing, filings, rules) : null));
        }

        // IRAS counts the net error across every period one return corrects, so errors that together pass S$3,000 each need a GST F7.
        foreach (var together in checks.Where(c => c.IsCarried).GroupBy(c => c.Into!.Start).ToList())
        {
            if (Math.Abs(together.Sum(c => c.Correction.NetError)) <= SalesTaxForms.SingaporeNextReturnLimit)
                continue;
            foreach (SingaporeFiledCheck check in together)
                checks[checks.IndexOf(check)] = check with { Correction = check.Correction with { Reason = SingaporeF7Reason.PeriodsTogetherOverLimit } };
        }

        return new SingaporeReturnPlan(checks);
    }

    /// <summary>A period's GST F5 from its books with the corrections it carries; Box 8 of this form is what the period owes everywhere the app shows it.</summary>
    public static SalesTaxForm Form(CompanyData data, TaxRegistration reg, SalesTaxPeriods.Period period, SalesTaxRulesService? rules = null,
        SingaporeReturnPlan? plan = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        return Form(SalesTaxFormBooks.For(data, reg, period, rules), plan ?? Plan(data, reg, rules), period);
    }

    /// <summary>A filed period's return as it should read now, which is what its GST F7 shows, or a period still to file with what it carries.</summary>
    internal static SalesTaxForm Form(SalesTaxFormBooks books, SingaporeReturnPlan plan, SalesTaxPeriods.Period period) =>
        plan.For(period) is { } filed ? filed.Now : SalesTaxForms.Singapore(books, plan.CarriedInto(period));

    /// <summary>The first period after a filed return that no return covers yet, which is the next GST F5 the business files.</summary>
    private static SalesTaxPeriods.Period? NextToFile(CompanyData data, TaxRegistration reg, SalesTaxFiling after, List<SalesTaxFiling> filings,
        SalesTaxRulesService rules)
    {
        int yearStartMonth = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 1;
        SalesTaxPeriods.Period period = SalesTaxPeriods.Containing(after.PeriodEnd.AddDays(1), reg.Frequency, yearStartMonth);
        for (int i = 0; i < 240; i++)
        {
            DateTime start = period.Start < after.PeriodEnd.AddDays(1) ? after.PeriodEnd.AddDays(1) : period.Start;
            foreach (SalesTaxFiling filing in filings.Where(f => f.PeriodStart <= period.End && f.PeriodEnd >= start).OrderBy(f => f.PeriodStart))
            {
                if (filing.PeriodStart > start)
                    break;
                start = filing.PeriodEnd.AddDays(1);
            }

            if (start <= period.End)
            {
                return new SalesTaxPeriods.Period(start, period.End,
                    SalesTaxDueDates.For(reg, period.End, rules, data.Settings.Company.BusinessType, SalesTaxPeriods.HomeRegionOf(data, reg)));
            }

            period = SalesTaxPeriods.Containing(period.End.AddDays(1), reg.Frequency, yearStartMonth);
        }

        return null;
    }
}
