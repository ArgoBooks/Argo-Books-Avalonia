using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Federal;

/// <summary>What one federal tax charges on a payment: each side's tax and the wages it was worked out on.</summary>
public record UsTaxAmounts(decimal Employee, decimal Employer, decimal TaxableWages);

/// <summary>Social Security, Medicare, Additional Medicare and FUTA, each charging only the part of a payment under its yearly limit.</summary>
public static class UsFicaFuta
{
    public static UsTaxAmounts SocialSecurity(UsFederalRates rates, decimal wages, decimal wagesBefore)
    {
        decimal taxable = UnderLimit(wages, wagesBefore, rates.SocialSecurity.WageBase);
        decimal tax = Round(taxable * rates.SocialSecurity.Rate);

        return new UsTaxAmounts(tax, tax, taxable);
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

    /// <summary>The year's credit reduction owed on one employee's FUTA wages, which the caller caps at the wage base.</summary>
    public static decimal FutaCreditReduction(UsFederalRates rates, decimal yearFutaWages, string unemploymentState) =>
        Round(Math.Clamp(yearFutaWages, 0m, rates.Futa.WageBase) * CreditReduction(rates.Futa, unemploymentState));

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
