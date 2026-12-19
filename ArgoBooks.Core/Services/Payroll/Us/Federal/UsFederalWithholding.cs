using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Federal;

/// <summary>Federal income tax withholding by the Publication 15-T Worksheet 1A percentage method.</summary>
public static class UsFederalWithholding
{
    /// <summary>The tax to withhold from one pay period's taxable wages, rounded to the cent once at the end.</summary>
    /// <param name="extraWithholdingCut">How much of the W-4's step 4(c) extra to leave off, so take-home pay doesn't go below zero.</param>
    public static decimal IncomeTax(UsFederalRates rates, UsW4 w4, decimal periodWages, int periodsPerYear, bool nonresidentAlien,
        decimal extraWithholdingCut = 0m)
    {
        // The nonresident alien adjustment applies only to an employee who has wages subject to withholding.
        if (w4.Exempt || periodsPerYear <= 0 || periodWages <= 0m)
        {
            return 0m;
        }

        UsFederalWithholdingRates tables = rates.Withholding;
        bool form2020 = w4.Version == UsW4Version.Form2020OrLater;

        decimal wages = periodWages;
        if (nonresidentAlien)
        {
            wages += NonresidentAlienAdded(tables.NonresidentAlienAdded, form2020, periodsPerYear);
        }

        decimal annualWages = wages * periodsPerYear;
        decimal adjusted;
        List<UsWithholdingBracket> rows;
        decimal credits = 0m;

        if (form2020)
        {
            bool marriedJointly = w4.FilingStatus == UsFilingStatus.MarriedJointly;
            decimal line1g = w4.MultipleJobs
                ? 0m
                : marriedJointly ? tables.Form2020.Step1gMarriedJointly : tables.Form2020.Step1gOther;

            adjusted = Math.Max(0m, annualWages + w4.OtherIncome - (w4.Deductions + line1g));
            var set = w4.MultipleJobs ? tables.Form2020.Step2Checkbox : tables.Form2020.Standard;
            rows = set[w4.FilingStatus];
            credits = w4.DependentsAmount;
        }
        else
        {
            adjusted = Math.Max(0m, annualWages - (w4.Allowances * tables.Pre2020.AllowanceAmount));
            // The head of household schedule is not used for a form from 2019 or earlier.
            rows = w4.FilingStatus == UsFilingStatus.MarriedJointly ? tables.Pre2020.Married : tables.Pre2020.Single;
        }

        UsWithholdingBracket row = rows.Last(r => r.Over <= adjusted);
        decimal tentative = (row.TaxBase + ((adjusted - row.Over) * row.Rate)) / periodsPerYear;
        decimal afterCredits = Math.Max(0m, tentative - (credits / periodsPerYear));

        return Round(afterCredits + Math.Max(0m, w4.ExtraWithholding - extraWithholdingCut));
    }

    /// <summary>Flat-rate withholding on a supplemental payment, at the high rate on the part past the year's threshold; an exempt employee owes only the high-rate part.</summary>
    public static decimal Supplemental(UsFederalRates rates, decimal supplemental, decimal supplementalBeforeThisYear, bool exemptFromWithholding = false)
    {
        if (supplemental <= 0m)
        {
            return 0m;
        }

        UsSupplementalRates s = rates.Supplemental;
        (decimal atFlat, decimal atHigh) = SplitAtThreshold(s, supplemental, supplementalBeforeThisYear);

        return Round(((exemptFromWithholding ? 0m : atFlat) * s.Rate) + (atHigh * s.HighRate));
    }

    /// <summary>Publication 15's aggregate procedure on a supplemental payment: the tax on the period's regular and supplemental wages together less the tax withheld from the regular wages, at the high rate on the part past the year's threshold.</summary>
    /// <param name="extraWithholdingCut">How much of the W-4's step 4(c) extra to leave off, so take-home pay doesn't go below zero.</param>
    public static decimal SupplementalAggregate(UsFederalRates rates, UsW4 w4, decimal regularWages, decimal regularWithholding,
        decimal supplemental, decimal supplementalBeforeThisYear, int periodsPerYear, bool nonresidentAlien, decimal extraWithholdingCut = 0m)
    {
        if (supplemental <= 0m)
        {
            return 0m;
        }

        (decimal aggregated, decimal atHigh) = SplitAtThreshold(rates.Supplemental, supplemental, supplementalBeforeThisYear);
        decimal together = IncomeTax(rates, w4, regularWages + aggregated, periodsPerYear, nonresidentAlien, extraWithholdingCut);

        return Round(Math.Max(0m, together - regularWithholding) + (atHigh * rates.Supplemental.HighRate));
    }

    /// <summary>The part of a supplemental payment up to the year's high-rate threshold, and the part past it.</summary>
    private static (decimal Below, decimal Above) SplitAtThreshold(UsSupplementalRates s, decimal supplemental, decimal supplementalBeforeThisYear)
    {
        decimal below = Math.Clamp(s.HighThreshold - Math.Max(0m, supplementalBeforeThisYear), 0m, supplemental);
        return (below, supplemental - below);
    }

    private static decimal NonresidentAlienAdded(UsNonresidentAlienAmounts amounts, bool form2020, int periodsPerYear)
    {
        var perPeriod = form2020 ? amounts.Form2020PerPeriod : amounts.Pre2020PerPeriod;
        if (perPeriod.TryGetValue(periodsPerYear, out decimal listed))
        {
            return listed;
        }

        // A pay frequency the publication does not list spreads the annual amount over its periods.
        return (form2020 ? amounts.Form2020 : amounts.Pre2020) / periodsPerYear;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
