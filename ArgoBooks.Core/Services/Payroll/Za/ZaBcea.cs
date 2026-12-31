using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Hourly and daily rates and the premiums for overtime, Sunday and public holiday work, as the Basic Conditions of Employment Act sets them.</summary>
public static class ZaBcea
{
    /// <summary>The week section 35 of the Act assumes when the employee's usual hours aren't known.</summary>
    public const decimal DeemedHoursPerWeek = 45m;

    /// <summary>The working week a new South African employee starts with.</summary>
    public const decimal UsualDaysPerWeek = 5m;

    /// <summary>A monthly salary as an hourly rate, over 4⅓ weeks a month as section 35 says; unrounded, so the premiums worked from it round once.</summary>
    public static decimal HourlyRate(decimal monthlyPay, decimal hoursPerWeek) => monthlyPay * 3m / (Hours(hoursPerWeek) * 13m);

    public static decimal HourlyRateWeekly(decimal weeklyPay, decimal hoursPerWeek) => weeklyPay / Hours(hoursPerWeek);

    public static decimal Overtime(decimal hourly, decimal hours, ZaBceaRates r) => Cents(hourly * r.Overtime * hours);

    /// <summary>Sunday hours are paid in full at double, or at one and a half times for someone who usually works Sundays.</summary>
    public static decimal Sunday(decimal hourly, decimal hours, bool worksSundays, ZaBceaRates r) =>
        Cents(hourly * (worksSundays ? r.SundayOrdinary : r.Sunday) * hours);

    public static decimal PublicHoliday(decimal hourly, decimal hours, ZaBceaRates r) => Cents(hourly * r.PublicHoliday * hours);

    /// <summary>A day's pay from the period's salary, unrounded so leave paid out on it rounds once; a monthly salary is spread over the working days in an average month.</summary>
    public static decimal DayRate(decimal periodSalary, PayFrequency f, decimal daysPerWeek) => f switch
    {
        PayFrequency.Monthly => periodSalary * 12m / (Days(daysPerWeek) * 52m),
        PayFrequency.Biweekly => periodSalary / (Days(daysPerWeek) * 2m),
        PayFrequency.Weekly => periodSalary / Days(daysPerWeek),
        _ => throw new ZaPayrollNotSupportedException(ZaTaxYear.NoTwiceMonthlyTables),
    };

    /// <summary>The ordinary hours in an average month, unrounded.</summary>
    public static decimal MonthlyHours(decimal hoursPerWeek) => hoursPerWeek * 52m / 12m;

    /// <summary>The period's salary for the calendar days the employee was employed in it, rounded to cents.</summary>
    public static decimal ProRata(decimal periodSalary, DateTime periodStart, DateTime periodEnd, DateTime? started, DateTime? ended)
    {
        (decimal employed, decimal inPeriod) = DaysEmployed(periodStart, periodEnd, started, ended);
        return Cents(periodSalary * employed / inPeriod);
    }

    /// <summary>The share of the period the employee was employed for by calendar days, cut to four decimals as SARS's worked examples do, so 3 of 7 days is 0.4285.</summary>
    public static decimal Portion(DateTime periodStart, DateTime periodEnd, DateTime? started, DateTime? ended)
    {
        (decimal employed, decimal inPeriod) = DaysEmployed(periodStart, periodEnd, started, ended);
        return Math.Round(employed / inPeriod, 4, MidpointRounding.ToZero);
    }

    private static (decimal Employed, decimal InPeriod) DaysEmployed(DateTime periodStart, DateTime periodEnd, DateTime? started, DateTime? ended)
    {
        DateTime from = started is { } joined && joined.Date > periodStart.Date ? joined.Date : periodStart.Date;
        DateTime to = ended is { } left && left.Date < periodEnd.Date ? left.Date : periodEnd.Date;
        decimal inPeriod = (periodEnd.Date - periodStart.Date).Days + 1;
        return (to < from ? 0m : (to - from).Days + 1, inPeriod);
    }

    // An employee saved without usual hours or days still gets a rate instead of a division by zero.
    private static decimal Hours(decimal hoursPerWeek) => hoursPerWeek > 0m ? hoursPerWeek : DeemedHoursPerWeek;

    private static decimal Days(decimal daysPerWeek) => daysPerWeek > 0m ? daysPerWeek : UsualDaysPerWeek;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
