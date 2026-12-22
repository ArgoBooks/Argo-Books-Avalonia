using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>When a return is due, from the due rules in the agency's rules file (docs/Calculations.md §17).</summary>
public static class SalesTaxDueDates
{
    /// <summary>The due date of a return for a period ending on <paramref name="periodEnd"/>, or null when the country is unchecked or the agency has no rule for the frequency; a bloc's file gives its One Stop Shop rule.</summary>
    public static DateTime? For(SalesTaxRules? rules, string agencyId, DateTime periodEnd, SalesTaxFrequency frequency, string? businessType = null, string? filingMethodId = null)
    {
        List<DueRule>? due = rules?.Bloc != null ? rules.Bloc.OssDue : rules?.Agency(agencyId)?.Due;
        if (due?.FirstOrDefault(d => d.Frequency == frequency) is not { } rule)
        {
            return null;
        }

        DateTime end = periodEnd.Date;
        if (rule.Rule == DueRule.DaysAfterEnd)
        {
            return end.AddDays(rule.Days ?? 0);
        }

        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == end.Month
            && (e.BusinessTypes == null || (businessType != null && e.BusinessTypes.Contains(businessType, StringComparer.OrdinalIgnoreCase)))
            && (e.FilingMethods == null || (filingMethodId != null && e.FilingMethods.Contains(filingMethodId, StringComparer.OrdinalIgnoreCase))));
        DateTime month = new DateTime(end.Year, end.Month, 1).AddMonths(exception?.Months ?? rule.Months);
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

        if (file != null)
        {
            return For(file, reg.AgencyId, periodEnd, reg.Frequency, businessType, reg.FilingMethodId);
        }

        // The United States, the United Kingdom and Australia have no rules files yet, so their usual deadlines stand in until they do.
        string? country = Countries.Find(reg.Country)?.Name;
        return country is "United States" or "United Kingdom" or "Australia" ? SalesTaxPeriods.DueDate(periodEnd, reg.Frequency, country) : null;
    }
}
