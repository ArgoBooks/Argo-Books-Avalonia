using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>A pay line's UIF: the remuneration it counts after the month's ceiling, and the employee's and the employer's 1%.</summary>
public sealed record ZaUifLine(decimal Capped, decimal Employee, decimal Employer);

/// <summary>Works out UIF, which is due on PAYE remuneration less commission and severance, up to a ceiling for each calendar month of pay dates.</summary>
public static class ZaUif
{
    /// <summary>The remuneration UIF is worked on, before the retirement deduction.</summary>
    /// <param name="items">The line's pay items; commission and severance come off at the part each counted in <paramref name="remuneration"/>.</param>
    /// <param name="remuneration">The line's PAYE remuneration, holding every item's taxable part.</param>
    public static decimal Base(IReadOnlyList<ZaPayItem> items, decimal remuneration)
    {
        decimal excluded = items
            .Where(i => i.Code is ZaIrp5Codes.Commission or ZaIrp5Codes.Severance)
            .Sum(i => i.Taxable);
        return Math.Max(0m, remuneration - excluded);
    }

    /// <param name="uifBase">The line's remuneration for UIF, from <see cref="Base"/>.</param>
    /// <param name="cappedEarlierThisMonth">The capped remuneration of the employee's earlier lines with a pay date in the same calendar month.</param>
    /// <param name="contributes">False for an employee set as not contributing.</param>
    /// <param name="monthOrdinaryHours">The employee's ordinary hours in the pay date's month, this line's included.</param>
    public static ZaUifLine ForLine(decimal uifBase, decimal cappedEarlierThisMonth, bool contributes, decimal monthOrdinaryHours, DateTime payDate, ZaUifRates r)
    {
        if (!contributes || monthOrdinaryHours < r.MinimumMonthlyHours)
        {
            return new ZaUifLine(0m, 0m, 0m);
        }

        decimal room = Math.Max(0m, r.MonthlyCeiling.At(payDate) - cappedEarlierThisMonth);
        decimal capped = Math.Min(Math.Max(0m, uifBase), room);
        return new ZaUifLine(capped, Cents(capped * r.EmployeeRate), Cents(capped * r.EmployerRate));
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
