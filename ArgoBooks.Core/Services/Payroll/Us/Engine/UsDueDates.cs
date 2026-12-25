using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>One pay date's IRS taxes: federal income tax withheld and both shares of Social Security and Medicare.</summary>
public sealed record UsIrsLiability(DateTime PayDate, decimal Amount);

/// <summary>When a pay date's IRS taxes are due, and whether the $100,000 next-day rule set that date.</summary>
public sealed record UsIrsDue(DateTime DueDate, bool NextDay);

/// <summary>When US payroll deposits fall due, from Publication 15's IRS and FUTA rules and each state's and collector's due rules, rolled past weekends and the edition's federal holidays.</summary>
public static class UsDueDates
{
    #region Business days

    public static bool IsBusinessDay(DateTime day, IReadOnlyCollection<DateTime> holidays) =>
        day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.Contains(day.Date);

    /// <summary>The day itself when it is a business day, otherwise the next one.</summary>
    public static DateTime OnOrAfter(DateTime day, IReadOnlyCollection<DateTime> holidays)
    {
        var date = day.Date;
        while (!IsBusinessDay(date, holidays))
            date = date.AddDays(1);
        return date;
    }

    public static DateTime NextBusinessDay(DateTime day, IReadOnlyCollection<DateTime> holidays) =>
        OnOrAfter(day.Date.AddDays(1), holidays);

    /// <summary>The business day <paramref name="count"/> business days after <paramref name="day"/>.</summary>
    public static DateTime BusinessDaysAfter(DateTime day, int count, IReadOnlyCollection<DateTime> holidays)
    {
        var date = day.Date;
        for (var i = 0; i < count; i++)
            date = NextBusinessDay(date, holidays);
        return date;
    }

    #endregion

    #region IRS schedules

    /// <summary>The monthly schedule: the 15th of the month after the pay date.</summary>
    public static DateTime Monthly(DateTime payDate, IReadOnlyCollection<DateTime> holidays) =>
        OnOrAfter(DayOfMonth(payDate.Date.AddMonths(1), 15), holidays);

    /// <summary>The semiweekly schedule: three business days after the Wednesday-to-Friday or Saturday-to-Tuesday period, which is Publication 15's Wednesday or Friday with a day added for each holiday among those three weekdays.</summary>
    public static DateTime Semiweekly(DateTime payDate, IReadOnlyCollection<DateTime> holidays)
    {
        var day = payDate.Date;
        var periodEnd = day.DayOfWeek is DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday
            ? day.AddDays(DayOfWeek.Friday - day.DayOfWeek)
            : day.AddDays(((int)DayOfWeek.Tuesday - (int)day.DayOfWeek + 7) % 7);
        return BusinessDaysAfter(periodEnd, 3, holidays);
    }

    /// <summary>The quarterly return's due date, the last day of the month after the pay date's quarter, which is also when FUTA for the quarter is due.</summary>
    public static DateTime WithQuarterlyReturn(DateTime payDate, IReadOnlyCollection<DateTime> holidays) =>
        OnOrAfter(LastDayOfMonthAfterQuarter(payDate.Date), holidays);

    /// <summary>The annual return's due date, January 31 of the next year, as for Forms 944 and 940.</summary>
    public static DateTime WithAnnualReturn(int year, IReadOnlyCollection<DateTime> holidays) =>
        OnOrAfter(new DateTime(year + 1, 1, 31), holidays);

    /// <summary>The IRS due date of each pay date's taxes: the deposit schedule, the $100,000 next-day rule, and paying with the return under the de minimis.</summary>
    /// <param name="liabilities">Every approved pay run's IRS taxes, paid or not, since the rules count what was owed rather than what is left.</param>
    /// <param name="rulesFor">The next-day threshold and de minimis in force on a pay date; zero turns a rule off.</param>
    /// <param name="asOf">Today: a quarter's total is only known once the quarter is over, and a Form 944 year's once the year is.</param>
    public static IReadOnlyDictionary<DateTime, UsIrsDue> Irs(IEnumerable<UsIrsLiability> liabilities, UsIrsDepositSchedule schedule,
        bool filesForm944, Func<DateTime, UsDepositRules> rulesFor, IReadOnlyCollection<DateTime> holidays, DateTime asOf)
    {
        var days = liabilities
            .GroupBy(l => l.PayDate.Date)
            .Select(g => (Day: g.Key, Amount: g.Sum(l => l.Amount)))
            .OrderBy(d => d.Day)
            .ToList();

        var due = new Dictionary<DateTime, UsIrsDue>();
        var nextDayQuarters = new HashSet<(int Year, int Quarter)>();
        var nextDayYears = new HashSet<int>();
        DateTime? reachedNextDayOn = null;
        (DateTime Start, int Quarter, bool Semiweekly)? period = null;
        var accumulated = 0m;
        var pending = new List<DateTime>();

        foreach (var (day, amount) in days)
        {
            // A monthly depositor that reaches the next-day threshold is semiweekly from the next day through the following year.
            var semiweekly = schedule == UsIrsDepositSchedule.Semiweekly
                             || (reachedNextDayOn is { } reached && day > reached && day.Year <= reached.Year + 1);

            // A deposit period ends at the end of a semiweekly period or month, and also at a quarter's end.
            var key = (semiweekly ? SemiweeklyPeriodStart(day) : new DateTime(day.Year, day.Month, 1), QuarterIndex(day), semiweekly);
            if (key != period)
            {
                period = key;
                accumulated = 0m;
                pending.Clear();
            }

            accumulated += amount;
            pending.Add(day);

            var threshold = rulesFor(day).NextDayThreshold;
            if (threshold > 0m && accumulated >= threshold)
            {
                var nextDay = new UsIrsDue(NextBusinessDay(day, holidays), true);
                foreach (var earlier in pending)
                    due[earlier] = nextDay;

                nextDayQuarters.Add((day.Year, Quarter(day)));
                nextDayYears.Add(day.Year);
                if (schedule == UsIrsDepositSchedule.Monthly)
                    reachedNextDayOn = day;

                // Once a day reaches the threshold, accumulating starts again the next day.
                accumulated = 0m;
                pending.Clear();
            }
            else
            {
                due[day] = new UsIrsDue(semiweekly ? Semiweekly(day, holidays) : Monthly(day, holidays), false);
            }
        }

        var quarterTotals = days.GroupBy(d => (d.Day.Year, Quarter(d.Day))).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));
        var yearTotals = days.GroupBy(d => d.Day.Year).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));

        foreach (var (day, _) in days)
        {
            var deMinimis = rulesFor(day).QuarterlyDeMinimis;
            if (due[day].NextDay || deMinimis <= 0m)
                continue;

            var quarter = (day.Year, Quarter(day));
            var quarterUnder = !nextDayQuarters.Contains(quarter) && quarterTotals[quarter] < deMinimis;
            if (filesForm944)
            {
                // A year's or quarter's total is only known once it is over, so until then the deposit schedule's date stands.
                if (!nextDayYears.Contains(day.Year) && yearTotals[day.Year] < deMinimis && asOf.Date > new DateTime(day.Year, 12, 31))
                    due[day] = new UsIrsDue(WithAnnualReturn(day.Year, holidays), false);
                else if (quarterUnder && asOf.Date > QuarterEnd(day))
                    due[day] = new UsIrsDue(WithQuarterlyReturn(day, holidays), false);
            }
            else if (quarterUnder && asOf.Date > QuarterEnd(day))
            {
                due[day] = new UsIrsDue(WithQuarterlyReturn(day, holidays), false);
            }
        }

        return due;
    }

    #endregion

    #region FUTA

    /// <summary>When each quarter's undeposited FUTA is due: after the quarter in which the amount carried so far passes the deposit threshold, or with the fourth quarter by January 31.</summary>
    public static IReadOnlyDictionary<(int Year, int Quarter), DateTime> Futa(IReadOnlyDictionary<(int Year, int Quarter), decimal> undeposited,
        Func<int, decimal> thresholdFor, IReadOnlyCollection<DateTime> holidays)
    {
        var due = new Dictionary<(int Year, int Quarter), DateTime>();
        foreach (var year in undeposited.Keys.Select(k => k.Year).Distinct())
        {
            var carried = 0m;
            var quarters = new List<int>();
            for (var quarter = 1; quarter <= 4; quarter++)
            {
                carried += undeposited.GetValueOrDefault((year, quarter));
                quarters.Add(quarter);
                if (carried <= thresholdFor(year) && quarter < 4)
                    continue;

                var date = WithQuarterlyReturn(new DateTime(year, quarter * 3, 1), holidays);
                foreach (var q in quarters)
                    due[(year, q)] = date;
                carried = 0m;
                quarters.Clear();
            }
        }

        return due;
    }

    #endregion

    #region State and local rules

    /// <summary>The date a due rule gives, or null for a blank or unknown rule: dayOfNextMonth takes Day (a quarter's last month goes with the return, the last day of the month after, when QuarterEndWithReturn), dayOfMonthAfterQuarter takes Day, businessDaysAfterPayDate counts Days business days from the pay date, daysAfterPayDate and semiMonthly count Days calendar days from the pay date or from the half month ending the 15th or month end, and annual takes Month and Day of the next year.</summary>
    public static DateTime? ByRule(UsDueRule? rule, DateTime payDate, IReadOnlyCollection<DateTime> holidays)
    {
        var day = payDate.Date;
        DateTime? date = rule?.Rule switch
        {
            "dayOfNextMonth" => rule.QuarterEndWithReturn && day.Month % 3 == 0
                ? LastDayOfMonthAfterQuarter(day)
                : DayOfMonth(day.AddMonths(1), rule.Day ?? 15),
            "lastDayOfMonthAfterQuarter" => LastDayOfMonthAfterQuarter(day),
            "dayOfMonthAfterQuarter" => DayOfMonth(QuarterEnd(day).AddMonths(1), rule.Day ?? 31),
            "semiweeklyFederal" => Semiweekly(day, holidays),
            "daysAfterPayDate" => day.AddDays(rule.Days ?? 0),
            "businessDaysAfterPayDate" => BusinessDaysAfter(day, rule.Days ?? 0, holidays),
            "annual" => DayOfMonth(new DateTime(day.Year + 1, Math.Clamp(rule.Month ?? 1, 1, 12), 1), rule.Day ?? 31),
            "semiMonthly" => HalfMonthEnd(day).AddDays(rule.Days ?? 0),
            _ => null,
        };
        return date is { } d ? OnOrAfter(d, holidays) : null;
    }

    /// <summary>Due dates where tax builds up to a minimum before it is paid: the pay date that reaches it sets the date for everything carried to it, and what is still under at the quarter's end goes with the quarterly return.</summary>
    /// <param name="liabilities">Every approved pay run's tax for the deposit, paid or not, since the rule counts what was owed rather than what is left.</param>
    public static IReadOnlyDictionary<DateTime, DateTime> Carried(IEnumerable<(DateTime PayDate, decimal Amount)> liabilities, decimal minimum,
        Func<DateTime, DateTime> dueFor, IReadOnlyCollection<DateTime> holidays)
    {
        var due = new Dictionary<DateTime, DateTime>();
        var pending = new List<DateTime>();
        var accumulated = 0m;
        int? quarter = null;

        foreach (var (day, amount) in liabilities
                     .GroupBy(l => l.PayDate.Date)
                     .Select(g => (Day: g.Key, Amount: g.Sum(l => l.Amount)))
                     .OrderBy(d => d.Day))
        {
            if (QuarterIndex(day) != quarter)
            {
                quarter = QuarterIndex(day);
                accumulated = 0m;
                pending.Clear();
            }

            accumulated += amount;
            pending.Add(day);

            if (accumulated >= minimum)
            {
                var date = dueFor(day);
                foreach (var earlier in pending)
                    due[earlier] = date;
                accumulated = 0m;
                pending.Clear();
            }
            else
            {
                due[day] = WithQuarterlyReturn(day, holidays);
            }
        }

        return due;
    }

    /// <summary>The date for a deposit frequency when the edition has no rule for it; the weekly kinds take the semiweekly date so it is never late.</summary>
    public static DateTime ForFrequency(UsDepositFrequency frequency, DateTime payDate, IReadOnlyCollection<DateTime> holidays) => frequency switch
    {
        UsDepositFrequency.Semiweekly or UsDepositFrequency.Weekly or UsDepositFrequency.SemiMonthly => Semiweekly(payDate, holidays),
        UsDepositFrequency.Quarterly => WithQuarterlyReturn(payDate, holidays),
        UsDepositFrequency.Annually => WithAnnualReturn(payDate.Year, holidays),
        _ => Monthly(payDate, holidays),
    };

    #endregion

    #region Calendar

    public static int Quarter(DateTime date) => (date.Month - 1) / 3 + 1;

    private static int QuarterIndex(DateTime date) => date.Year * 4 + Quarter(date);

    /// <summary>The last day of the date's quarter.</summary>
    public static DateTime QuarterEnd(DateTime date)
    {
        var lastMonth = new DateTime(date.Year, Quarter(date) * 3, 1);
        return lastMonth.AddMonths(1).AddDays(-1);
    }

    private static DateTime LastDayOfMonthAfterQuarter(DateTime date)
    {
        var after = QuarterEnd(date).AddDays(1);
        return after.AddMonths(1).AddDays(-1);
    }

    /// <summary>The day in the date's month, or the month's last day when the month is shorter.</summary>
    private static DateTime DayOfMonth(DateTime month, int day) =>
        new(month.Year, month.Month, Math.Clamp(day, 1, DateTime.DaysInMonth(month.Year, month.Month)));

    private static DateTime HalfMonthEnd(DateTime date) =>
        date.Day <= 15 ? new DateTime(date.Year, date.Month, 15) : DayOfMonth(date, 31);

    private static DateTime SemiweeklyPeriodStart(DateTime day) =>
        day.DayOfWeek is DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday
            ? day.AddDays(DayOfWeek.Wednesday - day.DayOfWeek)
            : day.AddDays(-(((int)day.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7));

    #endregion
}
