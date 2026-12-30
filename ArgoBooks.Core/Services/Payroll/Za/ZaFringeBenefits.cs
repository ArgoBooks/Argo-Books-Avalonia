using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>A company car's benefit for one pay.</summary>
/// <param name="Value">The benefit after what the employee pays for the car, reported under 3802.</param>
/// <param name="Taxable">The share of it counted as remuneration for PAYE.</param>
public sealed record ZaCarBenefit(decimal Value, decimal Taxable);

/// <summary>The taxable value of a low-interest staff loan and of a company car for one pay.</summary>
public static class ZaFringeBenefits
{
    public static decimal OfficialRate(DateTime date, ZaFringeBenefitRates r) => r.OfficialRates.At(date);

    /// <summary>Interest at the official rate on the period's last day less what the employee pays, on the balance at the start of the period; a casual loan carries none.</summary>
    public static decimal LoanBenefit(decimal balanceAtStart, decimal employeeRate, DateTime periodEnd, int periodsInYear, ZaFringeBenefitRates r)
    {
        if (balanceAtStart <= r.CasualLoanLimit)
            return 0m;

        decimal rate = Math.Max(0m, OfficialRate(periodEnd, r) - employeeRate);
        return Cents(balanceAtStart * rate / periodsInYear);
    }

    public static ZaCarBenefit CompanyCar(ZaCompanyCar car, int periodsInYear, ZaFringeBenefitRates r)
    {
        decimal rate = car.MaintenancePlan ? r.CarRateWithPlan : r.CarRate;
        if (rate <= 0m)
            throw new ZaPayrollNotSupportedException("Argo Books doesn't have SARS's company car rates for this tax year.");

        decimal monthly = Math.Max(0m, car.DeterminedValue * rate - car.EmployeePaysMonthly);
        decimal value = monthly * 12m / periodsInYear;
        decimal inclusion = car.MostlyBusiness ? r.CarInclusionMostlyBusiness : r.CarInclusion;
        return new ZaCarBenefit(Cents(value), Cents(value * inclusion));
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
