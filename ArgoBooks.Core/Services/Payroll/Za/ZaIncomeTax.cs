using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>A year's income tax by SARS's brackets and rebates, which the PAYE formula annualises each pay to.</summary>
public static class ZaIncomeTax
{
    /// <summary>Tax from the brackets alone, before the rebates.</summary>
    public static decimal BracketTax(decimal annual, ZaIncomeTaxRates rates)
    {
        if (annual <= 0m)
        {
            return 0m;
        }

        ZaBracket bracket = rates.Brackets.Last(b => b.From <= annual);
        return bracket.Base + bracket.Rate * (annual - bracket.From);
    }

    /// <summary>The rebates for the age on the tax year's last day; -1, for an unknown birth date, counts as under 65.</summary>
    public static decimal Rebates(int age, ZaIncomeTaxRates rates)
    {
        decimal rebates = rates.Rebates.Primary;
        if (age >= 65)
        {
            rebates += rates.Rebates.Secondary;
        }

        if (age >= 75)
        {
            rebates += rates.Rebates.Tertiary;
        }

        return rebates;
    }

    /// <summary>The year's tax less the rebates, never below zero; left unrounded so a pay's tax is rounded only once.</summary>
    public static decimal AnnualTax(decimal annual, int age, ZaIncomeTaxRates rates) =>
        Math.Max(0m, BracketTax(annual, rates) - Rebates(age, rates));
}
