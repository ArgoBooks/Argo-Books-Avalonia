using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>When a return is due, from the due rules in the agency's rules file (docs/Calculations.md §17).</summary>
public static class SalesTaxDueDates
{
    /// <summary>The due date of a return for a period ending on <paramref name="periodEnd"/>, or null when the country is unchecked or the agency has no rule for the frequency; a bloc's file gives its One Stop Shop rule.</summary>
    /// <param name="extraMonths">Months added for a due extension the agency granted.</param>
    public static DateTime? For(SalesTaxRules? rules, string agencyId, DateTime periodEnd, SalesTaxFrequency frequency, string? businessType = null, string? filingMethodId = null,
        int extraMonths = 0)
    {
        TaxAgencyRule? agency = rules?.Bloc != null ? null : rules?.Agency(agencyId);
        List<DueRule>? due = rules?.Bloc != null ? rules.Bloc.OssDue : agency?.Due;
        if (due?.FirstOrDefault(d => d.Frequency == frequency) is not { } rule)
        {
            return null;
        }

        DateTime date = Unmoved(rule, periodEnd.Date, businessType, filingMethodId, extraMonths);
        if (rule.NextWorkingDay)
        {
            while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                date = date.AddDays(1);
        }

        return OffTheWeekend(date, agency?.Weekend);
    }

    private static DateTime OffTheWeekend(DateTime date, string? weekend) => (weekend, date.DayOfWeek) switch
    {
        (TaxAgencyRule.WeekendBefore, DayOfWeek.Saturday) => date.AddDays(-1),
        (TaxAgencyRule.WeekendBefore, DayOfWeek.Sunday) => date.AddDays(-2),
        (TaxAgencyRule.WeekendAfter, DayOfWeek.Saturday) => date.AddDays(2),
        (TaxAgencyRule.WeekendAfter, DayOfWeek.Sunday) => date.AddDays(1),
        _ => date,
    };

    private static DateTime Unmoved(DueRule rule, DateTime end, string? businessType, string? filingMethodId, int extraMonths)
    {
        if (rule.Rule == DueRule.DaysAfterEnd)
        {
            return end.AddDays(rule.Days ?? 0).AddMonths(extraMonths);
        }

        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == end.Month
            && (e.BusinessTypes == null || (businessType != null && e.BusinessTypes.Contains(businessType, StringComparer.OrdinalIgnoreCase)))
            && (e.FilingMethods == null || (filingMethodId != null && e.FilingMethods.Contains(filingMethodId, StringComparer.OrdinalIgnoreCase))));
        DateTime month = new DateTime(end.Year, end.Month, 1).AddMonths((exception?.Months ?? rule.Months) + extraMonths);
        int? day = exception?.Day ?? (rule.Rule == DueRule.DayOfMonth ? rule.Day : null);
        if (day is { } dayOfMonth)
        {
            return new DateTime(month.Year, month.Month, Math.Min(dayOfMonth, DateTime.DaysInMonth(month.Year, month.Month)));
        }

        return month.AddMonths(1).AddDays(-1 + (rule.Days ?? 0));
    }

    /// <summary>The due date of the registration's return for a period ending on <paramref name="periodEnd"/>, at its frequency; null where Argo Books knows no due date.</summary>
    public static DateTime? For(TaxRegistration reg, DateTime periodEnd, SalesTaxRulesService? rules = null, string? businessType = null)
    {
        rules ??= SalesTaxRulesService.Shared;
        SalesTaxRules? file = rules.For(reg.Country);
        if (reg.IsOss)
        {
            return file?.MemberOf is { } bloc ? For(rules.Bloc(bloc), reg.AgencyId, periodEnd, reg.Frequency, businessType, reg.FilingMethodId) : null;
        }

        return file != null ? For(file, reg.AgencyId, periodEnd, reg.Frequency, businessType, reg.FilingMethodId, ExtensionMonths(reg, file)) : null;
    }

    /// <summary>The months the agency's due extension adds to the registration's returns, or 0 when it has none or the business doesn't use it.</summary>
    public static int ExtensionMonths(TaxRegistration reg, SalesTaxRules? file) =>
        reg.DueExtended && !reg.IsOss && file?.Agency(reg.AgencyId)?.DueExtension is { } extension && extension.Frequencies.Contains(reg.Frequency)
            ? extension.Months
            : 0;
}
