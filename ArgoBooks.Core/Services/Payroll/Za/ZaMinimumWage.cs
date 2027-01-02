using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The minimum wage that applies to an employee and the check of their ordinary hourly pay against it.</summary>
public static class ZaMinimumWage
{
    /// <summary>The hourly minimum in force on the day: the national minimum wage, the public works rate, or the employer's own figure.</summary>
    public static decimal MinimumFor(ZaWageMeasure measure, DateTime date, ZaMinimumWageRates r) => measure.Kind switch
    {
        ZaWageMeasureKind.PublicWorks => r.PublicWorks.At(date),
        ZaWageMeasureKind.Own when measure.OwnHourly > 0m => measure.OwnHourly,
        _ => r.National.At(date),
    };

    /// <summary>The ordinary hourly pay, unrounded: an hourly employee's rate, or the period's ordinary pay over the ordinary hours in it.</summary>
    public static decimal OrdinaryHourly(Employee e, decimal periodOrdinaryPay, PayFrequency f)
    {
        if (e.PayType == PayType.Hourly)
            return e.PayRate;

        decimal hours = e.StandardHoursPerWeek ?? 0m;
        return f switch
        {
            PayFrequency.Monthly => ZaBcea.HourlyRate(periodOrdinaryPay, hours),
            PayFrequency.Biweekly => ZaBcea.HourlyRateWeekly(periodOrdinaryPay / 2m, hours),
            PayFrequency.Weekly => ZaBcea.HourlyRateWeekly(periodOrdinaryPay, hours),
            _ => throw new ZaPayrollNotSupportedException(ZaTaxYear.NoTwiceMonthlyTables),
        };
    }

    /// <summary>True when the pay falls short of the minimum by any amount, because even a fraction of a cent an hour breaks the law and loses the month's ETI.</summary>
    public static bool IsBelow(decimal hourly, ZaWageMeasure measure, DateTime date, ZaMinimumWageRates r) => hourly < MinimumFor(measure, date, r);
}
