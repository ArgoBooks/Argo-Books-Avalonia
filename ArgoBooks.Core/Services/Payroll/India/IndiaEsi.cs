using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Works out ESI coverage and contributions, which are rounded up to the next rupee.</summary>
public static class IndiaEsi
{
    /// <summary>
    /// Covered when the monthly Code wages are within the ceiling, or were when the six-month contribution period began, or
    /// when the employee was covered earlier in the period, in Argo Books or before it: wages that rise above the ceiling
    /// during a period leave cover in place until it ends.
    /// </summary>
    /// <param name="codeWagesAtPeriodStart">The monthly Code wages on the salary in force when the period began, or when the employee joined during it.</param>
    public static bool IsCovered(IndiaEmployee employee, decimal monthlyCodeWages, DateTime wageMonth,
        IReadOnlyList<PayRunLine> earlierThisTaxYear, IndiaEsiRates rates, decimal? codeWagesAtPeriodStart = null)
    {
        decimal ceiling = employee.HasDisability ? rates.DisabilityWageCeiling : rates.WageCeiling;
        if (monthlyCodeWages <= ceiling || codeWagesAtPeriodStart <= ceiling)
            return true;

        DateTime periodStart = rates.PeriodStart(wageMonth);
        bool InPeriod(DateTime month)
        {
            var first = new DateTime(month.Year, month.Month, 1);
            return first >= periodStart && first <= wageMonth;
        }

        return earlierThisTaxYear.Any(l => l.India is { EsiCovered: true } india && InPeriod(india.WageMonth))
               || employee.TaxYears.SelectMany(t => t.PaidBeforeArgo).Any(m => m.Esi > 0m && InPeriod(m.Month));
    }

    /// <summary>The employee's and the employer's ESI on the month's Code wages; someone paid at most the low daily wage pays no share.</summary>
    public static (decimal Employee, decimal Employer) Contributions(decimal codeWages, decimal daysPaid, IndiaEsiRates rates)
    {
        bool lowWage = daysPaid > 0m && codeWages / daysPaid <= rates.NoEmployeeShareDailyWage;
        return (lowWage ? 0m : Math.Ceiling(rates.EmployeeRate * codeWages), Math.Ceiling(rates.EmployerRate * codeWages));
    }

    /// <summary>The last day of the contribution period the month falls in, which an employee's cover lasts until.</summary>
    public static DateTime CoveredUntil(DateTime wageMonth, IndiaEsiRates rates)
    {
        DateTime start = rates.PeriodStart(wageMonth);
        DateTime next = start.AddMonths(1);
        while (!rates.PeriodStartMonths.Contains(next.Month) && next < start.AddMonths(12))
            next = next.AddMonths(1);
        return next.AddDays(-1);
    }
}
