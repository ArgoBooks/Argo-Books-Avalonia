using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>When a return is due, from the due rules in the agency's rules file (docs/Calculations.md §17).</summary>
public static class SalesTaxDueDates
{
    /// <summary>The due date of a return for a period ending on <paramref name="periodEnd"/>, or null when the country is unchecked or the agency has no rule for the frequency; a bloc's file gives its One Stop Shop rule.</summary>
    /// <param name="extraMonths">Months added for a due extension the agency granted.</param>
    /// <param name="region">The business's own province or state code.</param>
    public static DateTime? For(SalesTaxRules? rules, string agencyId, DateTime periodEnd, SalesTaxFrequency frequency, string? businessType = null, string? filingMethodId = null,
        int extraMonths = 0, string? region = null)
    {
        TaxAgencyRule? agency = rules?.Bloc != null ? null : rules?.Agency(agencyId);
        List<DueRule>? due = rules?.Bloc != null ? rules.Bloc.OssDue : agency?.Due;
        if (due?.FirstOrDefault(d => d.Frequency == frequency) is not { } rule)
        {
            return null;
        }

        return Moved(agency, rule, Unmoved(rule, periodEnd.Date, businessType, filingMethodId, extraMonths, region));
    }

    internal static DateTime OffTheWeekend(DateTime date, string? weekend) => (weekend, date.DayOfWeek) switch
    {
        (TaxAgencyRule.WeekendBefore, DayOfWeek.Saturday) => date.AddDays(-1),
        (TaxAgencyRule.WeekendBefore, DayOfWeek.Sunday) => date.AddDays(-2),
        (TaxAgencyRule.WeekendAfter, DayOfWeek.Saturday) => date.AddDays(2),
        (TaxAgencyRule.WeekendAfter, DayOfWeek.Sunday) => date.AddDays(1),
        _ => date,
    };

    internal static DateTime Unmoved(DueRule rule, DateTime end, string? businessType, string? filingMethodId, int extraMonths, string? region)
    {
        if (rule.Rule == DueRule.DaysAfterEnd)
        {
            return end.AddDays(rule.Days ?? 0).AddMonths(extraMonths);
        }

        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == end.Month
            && (e.BusinessTypes == null || (businessType != null && e.BusinessTypes.Contains(businessType, StringComparer.OrdinalIgnoreCase)))
            && (e.FilingMethods == null || (filingMethodId != null && e.FilingMethods.Contains(filingMethodId, StringComparer.OrdinalIgnoreCase)))
            && (e.Regions == null || (region != null && e.Regions.Contains(region, StringComparer.OrdinalIgnoreCase))));
        DateTime month = new DateTime(end.Year, end.Month, 1).AddMonths((exception?.Months ?? rule.Months) + extraMonths);
        int? day = exception?.Day ?? (rule.Rule == DueRule.DayOfMonth ? rule.Day : null);
        if (day is { } dayOfMonth)
        {
            return new DateTime(month.Year, month.Month, Math.Min(dayOfMonth, DateTime.DaysInMonth(month.Year, month.Month)));
        }

        return month.AddMonths(1).AddDays(-1 + (rule.Days ?? 0));
    }

    /// <summary>The due date of the registration's return for a period ending on <paramref name="periodEnd"/>, at its frequency; null where Argo Books knows no due date.</summary>
    public static DateTime? For(TaxRegistration reg, DateTime periodEnd, SalesTaxRulesService? rules = null, string? businessType = null, string? region = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        SalesTaxRules? file = rules.For(reg.Country);
        if (reg.IsOss)
        {
            return file?.MemberOf is { } bloc ? For(rules.Bloc(bloc), reg.AgencyId, periodEnd, reg.Frequency, businessType, reg.FilingMethodId) : null;
        }

        return file != null ? For(file, reg.AgencyId, periodEnd, reg.Frequency, businessType, reg.FilingMethodId, ExtensionMonths(reg, file), region) : null;
    }

    /// <summary>The months the agency's due extension adds to the registration's returns, or 0 when it has none or the business doesn't use it.</summary>
    public static int ExtensionMonths(TaxRegistration reg, SalesTaxRules? file) =>
        reg.DueExtended && !reg.IsOss && file?.Agency(reg.AgencyId)?.DueExtension is { } extension && extension.Frequencies.Contains(reg.Frequency)
            ? extension.Months
            : 0;

    /// <summary>The days each month's tax of the registration's period is due to be paid ahead of the return, as under India's quarterly returns with monthly payments; empty when the period is paid with its return.</summary>
    public static IReadOnlyList<MonthlyPayment> PaymentsFor(TaxRegistration reg, DateTime periodStart, DateTime periodEnd, SalesTaxRulesService? rules = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        if (reg.IsOss || rules.For(reg.Country) is not { } file || file.Agency(reg.AgencyId) is not { } agency
            || agency.Due.FirstOrDefault(d => d.Frequency == reg.Frequency) is not { MonthlyPayments: { } payments } rule
            || (payments.FilingMethods != null && !payments.FilingMethods.Contains(reg.FilingMethodId, StringComparer.OrdinalIgnoreCase)))
        {
            return [];
        }

        var list = new List<MonthlyPayment>();
        for (DateTime month = new(periodStart.Year, periodStart.Month, 1); month <= periodEnd.Date; month = month.AddMonths(1))
        {
            bool last = month.Year == periodEnd.Year && month.Month == periodEnd.Month;
            if (last && payments.LastMonthWithReturn)
            {
                break;
            }

            DateTime next = month.AddMonths(1);
            DateTime due = new(next.Year, next.Month, Math.Min(payments.Day, DateTime.DaysInMonth(next.Year, next.Month)));
            list.Add(new MonthlyPayment(month, Moved(agency, rule, due)));
        }

        return list;
    }

    /// <summary>The date a return is really due: the agency's moved date when it published one, otherwise the date moved off a weekend the way the rule or the agency moves those.</summary>
    private static DateTime Moved(TaxAgencyRule? agency, DueRule rule, DateTime due) =>
        agency?.DueDateMoves?.FirstOrDefault(m => m.From.Date == due) is { } move ? move.To.Date : OffTheWeekend(due, rule.Weekend ?? agency?.Weekend);
}

/// <summary>One month's tax paid ahead of its period's return: the month, as its first day, and the day the payment is due.</summary>
public sealed record MonthlyPayment(DateTime Month, DateTime Due);
