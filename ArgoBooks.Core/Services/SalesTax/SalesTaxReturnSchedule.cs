using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>One return, payment or statement a business owes for a period, with the day it is due and the day the rules gave before any extension.</summary>
public sealed record ScheduledReturn(ReturnRule Rule, DateTime PeriodStart, DateTime PeriodEnd, DateTime Due, DateTime RulesDue)
{
    /// <summary>True when the agency moved the due date by an extension.</summary>
    public bool Extended => Due != RulesDue;
}

/// <summary>The facts about a registration that decide which returns it files and when.</summary>
/// <param name="Turnover">The business's turnover between two dates, or null when it isn't known; a return with a turnover floor is listed when it isn't.</param>
public sealed record ReturnFacts(
    string FilingMethodId,
    SalesTaxFrequency Frequency,
    int YearStartMonth,
    string? Region = null,
    string? BusinessType = null,
    Func<DateTime, DateTime, decimal?>? Turnover = null);

/// <summary>Every return, payment and statement a registration owes, from the returns its agency's rules file lists, such as India's GSTR-1, GSTR-3B, PMT-06 and GSTR-9.</summary>
public static class SalesTaxReturnSchedule
{
    /// <summary>The returns whose periods end between the two dates, earliest due first; empty when the agency lists no returns.</summary>
    public static IReadOnlyList<ScheduledReturn> EndingBetween(SalesTaxRules? rules, string agencyId, ReturnFacts facts, DateTime from, DateTime to)
    {
        if (rules?.Agency(agencyId) is not { Returns: { } returns } agency)
        {
            return [];
        }

        var list = new List<(ScheduledReturn Return, int Order)>();
        for (int order = 0; order < returns.Count; order++)
        {
            ReturnRule rule = returns[order];
            if (!Files(rule, facts))
            {
                continue;
            }

            foreach (SalesTaxPeriods.Period period in SalesTaxPeriods.Between(from.Date, to.Date, rule.Due.Frequency, facts.YearStartMonth))
            {
                if (period.End < from.Date || period.End > to.Date || !Covers(rule, period, facts))
                {
                    continue;
                }

                list.Add((Scheduled(agency, rule, period, facts), order));
            }
        }

        return list.OrderBy(r => r.Return.Due).ThenBy(r => r.Order).Select(r => r.Return).ToList();
    }

    /// <summary>The returns due between the two dates, earliest first, including a yearly return whose year ended months before.</summary>
    public static IReadOnlyList<ScheduledReturn> DueBetween(SalesTaxRules? rules, string agencyId, ReturnFacts facts, DateTime from, DateTime to) =>
        EndingBetween(rules, agencyId, facts, from.Date.AddMonths(-24), to)
            .Where(r => r.Due >= from.Date && r.Due <= to.Date)
            .ToList();

    /// <summary>The facts of a registration, read from the company: its own state, its business type and its tax year.</summary>
    public static ReturnFacts FactsOf(CompanyData data, TaxRegistration reg, SalesTaxRules? rules = null,
        Func<DateTime, DateTime, decimal?>? turnover = null)
    {
        int yearStart = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : rules?.Agency(reg.AgencyId)?.DefaultYearStartMonth ?? 1;
        return new ReturnFacts(reg.FilingMethodId, reg.Frequency, yearStart, SalesTaxPeriods.HomeRegionOf(data, reg),
            data.Settings.Company.BusinessType, turnover);
    }

    /// <summary>The returns a company's registration owes for periods ending between the two dates.</summary>
    public static IReadOnlyList<ScheduledReturn> EndingBetween(CompanyData data, TaxRegistration reg, DateTime from, DateTime to,
        SalesTaxRulesService? rules = null, Func<DateTime, DateTime, decimal?>? turnover = null)
    {
        if (reg.IsOss || (rules ?? SalesTaxRulesService.Shared).For(reg.Country) is not { } file)
        {
            return [];
        }

        return EndingBetween(file, reg.AgencyId, FactsOf(data, reg, file, turnover), from, to);
    }

    private static bool Files(ReturnRule rule, ReturnFacts facts) =>
        (rule.FilingMethods == null || rule.FilingMethods.Contains(facts.FilingMethodId, StringComparer.OrdinalIgnoreCase))
        && (rule.Frequencies == null || rule.Frequencies.Contains(facts.Frequency));

    private static bool Covers(ReturnRule rule, SalesTaxPeriods.Period period, ReturnFacts facts)
    {
        if ((rule.From is { } first && period.End < first.Date) || (rule.To is { } last && period.End > last.Date))
        {
            return false;
        }

        if (rule.MonthsOfPeriod is { } months)
        {
            DateTime registrationStart = SalesTaxPeriods.Containing(period.Start, facts.Frequency, facts.YearStartMonth).Start;
            int position = (period.Start.Year - registrationStart.Year) * 12 + period.Start.Month - registrationStart.Month + 1;
            if (!months.Contains(position))
            {
                return false;
            }
        }

        return rule.TurnoverAbove is not { } floor || facts.Turnover?.Invoke(period.Start, period.End) is not { } turnover || turnover > floor;
    }

    private static ScheduledReturn Scheduled(TaxAgencyRule agency, ReturnRule rule, SalesTaxPeriods.Period period, ReturnFacts facts)
    {
        DateTime unmoved = SalesTaxDueDates.Unmoved(rule.Due, period.End, facts.BusinessType, facts.FilingMethodId, 0, facts.Region);
        DateTime rulesDue = SalesTaxDueDates.OffTheWeekend(unmoved, rule.Due.Weekend ?? agency.Weekend);
        DateTime due = rule.DueDateMoves?.FirstOrDefault(m => m.From.Date == unmoved) is { } move ? move.To.Date : rulesDue;
        return new ScheduledReturn(rule, period.Start, period.End, due, rulesDue);
    }
}
