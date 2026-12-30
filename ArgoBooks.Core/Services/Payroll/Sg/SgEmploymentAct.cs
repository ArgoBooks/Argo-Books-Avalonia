using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>The Employment Act's rates of pay, overtime, rest day and holiday pay, incomplete months, Part 4 cover, deduction limits and annual leave, by MOM's formulas.</summary>
public static class SgEmploymentAct
{
    private const decimal WeeksInYear = 52m;

    /// <summary>The hourly basic rate overtime is paid on: 12 × monthly basic ÷ (52 × the normal hours a week), to the cent, and at most the cap for a non-workman.</summary>
    public static decimal HourlyBasic(SgEmploymentActRates ea, decimal monthlyBasic, bool workman)
    {
        decimal hourly = Cents(12m * monthlyBasic / (WeeksInYear * ea.HoursPerWeek));
        return workman ? hourly : Math.Min(hourly, ea.NonWorkmanHourlyCap);
    }

    /// <summary>A day's pay at a monthly rate: 12 × monthly ÷ (52 × days a week), to the cent. On the basic rate it pays rest day and holiday work; on the gross rate, leave, notice and absence.</summary>
    public static decimal DailyRate(decimal monthly, SgWorkWeek week) =>
        Cents(12m * monthly / (WeeksInYear * SgWorkCalendar.DaysAWeek(week)));

    /// <summary>The overtime hourly rate, rounded to the cent, times the hours.</summary>
    public static decimal OvertimePay(SgEmploymentActRates ea, decimal hourlyBasic, decimal hours)
    {
        // Rounding the hourly rate before multiplying by the hours is how MOM's own examples come to 78.70 and 40.80.
        decimal rate = Cents(hourlyBasic * ea.OvertimeMultiplier);
        return Cents(rate * hours);
    }

    /// <summary>Rest days worked at the employer's request pay 2 days' basic for over half a day and 1 day for half or less; at the employee's request, 1 day and half a day.</summary>
    public static decimal RestDayPay(decimal dailyBasic, SgRestDays days) =>
        Cents(dailyBasic * (2m * days.EmployerFull + days.EmployerHalf + days.EmployeeFull + 0.5m * days.EmployeeHalf));

    /// <summary>An extra day's basic pay for each public holiday worked.</summary>
    public static decimal HolidayPay(decimal dailyBasic, decimal days) => Cents(dailyBasic * days);

    /// <summary>The monthly gross rate ÷ the month's working days × the days worked, to the cent.</summary>
    public static decimal IncompleteMonth(decimal monthlyGross, decimal workingDays, decimal daysWorked)
    {
        if (workingDays <= 0m)
            return 0m;

        // Work beyond the month's working days is paid as overtime or rest day work, not as more salary.
        decimal days = Math.Clamp(daysWorked, 0m, workingDays);
        return Cents(monthlyGross * days / workingDays);
    }

    /// <summary>Part 4 covers a workman up to the workman limit and anyone else up to the lower limit, and never a manager or executive.</summary>
    public static bool CoveredByPart4(SgEmploymentActRates ea, bool workman, bool managerOrExecutive, decimal monthlyBasic) =>
        !managerOrExecutive && monthlyBasic <= (workman ? ea.WorkmanBasicLimit : ea.NonWorkmanBasicLimit);

    /// <summary>One DeductionOverLimit when damage, accommodation, the advance or the loan instalment is over its share of the pay, or, except on a final pay, everything but absence, advances and loans is over the total share.</summary>
    public static IReadOnlyList<SgNoteKind> DeductionProblems(SgEmploymentActRates ea, decimal pay, IReadOnlyList<SgDeduction> deductions, bool finalPay)
    {
        decimal Sum(Func<SgDeductionKind, bool> counts) => deductions.Where(d => counts(d.Kind)).Sum(d => d.Amount);
        bool Over(decimal amount, decimal percent) => amount > pay * percent / 100m;

        bool over = Over(Sum(k => k == SgDeductionKind.Damage), ea.DamageLimitPercent)
            || Over(Sum(k => k == SgDeductionKind.Accommodation), ea.AccommodationLimitPercent)
            || Over(Sum(k => k == SgDeductionKind.Advance), ea.AdvanceLimitPercent)
            || Over(Sum(k => k == SgDeductionKind.Loan), ea.AdvanceLimitPercent)
            || (!finalPay && Over(Sum(k => k is not (SgDeductionKind.Absence or SgDeductionKind.Advance or SgDeductionKind.Loan)), ea.TotalDeductionLimitPercent));
        return over ? [SgNoteKind.DeductionOverLimit] : [];
    }

    /// <summary>The days of annual leave a year gives in the year of service the date falls in, before any pro-rating; 0 before the start date.</summary>
    public static int AnnualLeaveDays(SgEmploymentActRates ea, DateTime started, DateTime asOf)
    {
        if (asOf.Date < started.Date || ea.AnnualLeaveDays.Count == 0)
            return 0;

        int completedYears = asOf.Year - started.Year;
        if (started.Date.AddYears(completedYears) > asOf.Date)
            completedYears--;
        return ea.AnnualLeaveDays[Math.Min(completedYears, ea.AnnualLeaveDays.Count - 1)];
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
