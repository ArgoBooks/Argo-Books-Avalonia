using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The medical scheme fees tax credit, and the additional credit for someone 65 or older, that come off a pay's tax.</summary>
public static class ZaMedicalCredits
{
    /// <summary>The month's credit for everyone the medical aid covers, the employee included.</summary>
    public static decimal MonthlyCredit(int members, ZaIncomeTaxRates rates)
    {
        if (members <= 0)
        {
            return 0m;
        }

        ZaMedicalCreditRates credit = rates.MedicalCredit;
        return credit.Main + (members >= 2 ? credit.FirstDependant : 0m) + Math.Max(0, members - 2) * credit.Additional;
    }

    /// <summary>One pay's credit: the monthly credit times 12 over the pays in the year, so a weekly or fortnightly year adds up to the assessment's twelve months.</summary>
    public static decimal PeriodCredit(int members, int periodsInYear, ZaIncomeTaxRates rates) =>
        Round(MonthlyCredit(members, rates) * 12m / periodsInYear);

    /// <summary>One pay's additional credit for someone 65 or older: a share of the monthly fees above three times the monthly credit.</summary>
    public static decimal PeriodAdditionalCredit(int age, int members, decimal monthlyFees, int periodsInYear, ZaIncomeTaxRates rates)
    {
        if (age < 65 || members <= 0)
        {
            return 0m;
        }

        decimal above = Math.Max(0m, monthlyFees - 3m * MonthlyCredit(members, rates));
        return Round(rates.AdditionalMedicalRate * above * 12m / periodsInYear);
    }

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
