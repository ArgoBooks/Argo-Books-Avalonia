using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>Which GST scheme a registration is on each day, composition between its composition dates and regular before and after, and the returns each scheme owes.</summary>
public static class GstSchemes
{
    private static readonly DateTime Forever = DateTime.MaxValue.Date;

    /// <summary>The first and last day on composition, or null for a registration never on it; one on composition with no first day has been on it since it registered.</summary>
    public static (DateTime From, DateTime Until)? CompositionSpan(TaxRegistration reg)
    {
        var india = reg.India;
        DateTime from = india?.CompositionFrom?.Date ?? DateTime.MinValue;
        if (india?.CompositionUntil is { } until)
        {
            return (from, until.Date);
        }

        return IndiaCompany.IsComposition(reg) ? (from, Forever) : null;
    }

    public static bool CompositionOn(TaxRegistration reg, DateTime date) =>
        CompositionSpan(reg) is { } span && date.Date >= span.From && date.Date <= span.Until;

    /// <summary>True for a return only a composition dealer files, such as CMP-08 and GSTR-4.</summary>
    public static bool ForComposition(ReturnRule rule) =>
        rule.FilingMethods?.Contains(IndiaCompany.CompositionMethodId, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>The registration as it files under the scheme: itself when that is its scheme now, otherwise a copy under the other filing method that keeps its composition days.</summary>
    public static TaxRegistration Under(TaxRegistration reg, bool composition)
    {
        if (composition == IndiaCompany.IsComposition(reg) || CompositionSpan(reg) is not { } span)
        {
            return reg;
        }

        var copy = reg.ShallowCopy();
        copy.FilingMethodId = composition ? IndiaCompany.CompositionMethodId : "regular";
        copy.India = (reg.India?.Copy() ?? new Models.India.GstRegistrationDetails()) with
        {
            CompositionFrom = span.From == DateTime.MinValue ? null : span.From,
            CompositionUntil = span.Until
        };
        return copy;
    }

    /// <summary>The registration a return is worked out with: under composition for CMP-08 and GSTR-4, and under the regular scheme for the others.</summary>
    public static TaxRegistration For(TaxRegistration reg, ScheduledReturn ret) => Under(reg, ForComposition(ret.Rule));

    /// <summary>The returns of each scheme the registration has been on whose periods end between the dates, each cut to the days of its period on that scheme.</summary>
    public static IReadOnlyList<ScheduledReturn> EndingBetween(CompanyData data, TaxRegistration reg, DateTime from, DateTime to,
        SalesTaxRulesService? rules = null, Func<DateTime, DateTime, decimal?>? turnover = null)
    {
        if (CompositionSpan(reg) is not { } span || (span.From == DateTime.MinValue && span.Until == Forever))
        {
            return SalesTaxReturnSchedule.EndingBetween(data, reg, from, to, rules, turnover);
        }

        var list = new List<ScheduledReturn>();
        foreach (bool composition in new[] { false, true })
        {
            foreach (ScheduledReturn ret in SalesTaxReturnSchedule.EndingBetween(data, Under(reg, composition), from, to, rules, turnover))
            {
                if (OnScheme(ret, span, composition) is { } cut)
                {
                    list.Add(cut);
                }
            }
        }

        return list.OrderBy(r => r.Due).ToList();
    }

    /// <summary>The return cut to the days of its period on the scheme, or null when it has none; a statement such as GSTR-2B keeps its whole period, as the portal issues it.</summary>
    private static ScheduledReturn? OnScheme(ScheduledReturn ret, (DateTime From, DateTime Until) span, bool composition)
    {
        DateTime start = ret.PeriodStart.Date, end = ret.PeriodEnd.Date;
        if (composition)
        {
            start = span.From > start ? span.From : start;
            end = span.Until < end ? span.Until : end;
        }
        else if (span.From > start)
        {
            end = span.From.AddDays(-1) < end ? span.From.AddDays(-1) : end;
        }
        else
        {
            start = span.Until == Forever ? Forever : span.Until.AddDays(1) > start ? span.Until.AddDays(1) : start;
        }

        if (start > end)
        {
            return null;
        }

        return ret.Rule.Kind == ReturnRule.KindStatement ? ret : ret with { PeriodStart = start, PeriodEnd = end };
    }
}
