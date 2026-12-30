using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The retirement fund contributions that come off a pay before tax.</summary>
public static class ZaRetirement
{
    /// <summary>The least of the employee's and the business's contributions, the set share of remuneration and the yearly cap shared over the pays.</summary>
    public static decimal Deduction(decimal contributions, decimal remuneration, int periodsInYear, ZaIncomeTaxRates rates)
    {
        decimal limit = Math.Min(rates.RetirementRate * remuneration, rates.RetirementCap / periodsInYear);
        return Math.Round(Math.Max(0m, Math.Min(contributions, limit)), 2, MidpointRounding.AwayFromZero);
    }
}
