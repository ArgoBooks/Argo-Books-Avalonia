using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Federal;

/// <summary>What one federal tax charges on a payment: each side's tax and the wages it was worked out on.</summary>
public record UsTaxAmounts(decimal Employee, decimal Employer, decimal TaxableWages);

/// <summary>Social Security, Medicare, Additional Medicare and FUTA, each charging only the part of a payment under its yearly limit.</summary>
public static class UsFicaFuta
{
    /// <param name="employeeTaxBefore">The employee's Social Security tax so far this year; with it, the pay that reaches the wage base withholds no more than the year's maximum leaves.</param>
    public static UsTaxAmounts SocialSecurity(UsFederalRates rates, decimal wages, decimal wagesBefore, decimal? employeeTaxBefore = null)
    {
        decimal taxable = UnderLimit(wages, wagesBefore, rates.SocialSecurity.WageBase);
        decimal tax = Round(taxable * rates.SocialSecurity.Rate);

        // Each pay's tax is rounded, so a year's pays can add up to a few cents over the maximum the W-2 allows unless the last one takes only what is left.
        decimal employee = tax;
        if (employeeTaxBefore is { } before && Math.Max(0m, wagesBefore) + Math.Max(0m, wages) >= rates.SocialSecurity.WageBase)
        {
            employee = Math.Min(tax, Math.Max(0m, Round(rates.SocialSecurity.WageBase * rates.SocialSecurity.Rate) - before));
        }

        return new UsTaxAmounts(employee, tax, taxable);
    }

    /// <summary>The employee also owes the Additional Medicare rate on the part of the year's wages past the threshold; the employer does not.</summary>
    public static UsTaxAmounts Medicare(UsFederalRates rates, decimal wages, decimal wagesBefore)
    {
        decimal taxable = Math.Max(0m, wages);
        decimal employer = Round(taxable * rates.Medicare.Rate);
        decimal over = taxable - UnderLimit(taxable, wagesBefore, rates.Medicare.AdditionalThreshold);
        decimal additional = Round(over * rates.Medicare.AdditionalRate);

        return new UsTaxAmounts(employer + additional, employer, taxable);
    }

    /// <summary>FUTA is paid by the employer only, at the rate after the maximum credit; any credit reduction is figured separately for the fourth quarter.</summary>
    public static UsTaxAmounts Futa(UsFederalRates rates, decimal wages, decimal wagesBefore, string unemploymentState)
    {
        decimal taxable = UnderLimit(wages, wagesBefore, rates.Futa.WageBase);
        decimal rate = rates.Futa.GrossRate - rates.Futa.MaxCredit;

        return new UsTaxAmounts(0m, Round(taxable * rate), taxable);
    }

    /// <summary>A state's credit reduction for the year: its employees' FUTA wages, each held to the wage base, added up and then multiplied by the rate, as Schedule A (Form 940) works it out.</summary>
    public static decimal FutaCreditReduction(UsFederalRates rates, IEnumerable<decimal> employeesYearFutaWages, string unemploymentState) =>
        Round(employeesYearFutaWages.Sum(w => Math.Clamp(w, 0m, rates.Futa.WageBase)) * CreditReduction(rates.Futa, unemploymentState));

    private static decimal CreditReduction(UsFutaRates futa, string state)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return 0m;
        }

        foreach ((string code, decimal reduction) in futa.CreditReductions)
        {
            if (string.Equals(code, state.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return reduction;
            }
        }

        return 0m;
    }

    private static decimal UnderLimit(decimal wages, decimal wagesBefore, decimal limit) =>
        Math.Clamp(limit - Math.Max(0m, wagesBefore), 0m, Math.Max(0m, wages));

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
