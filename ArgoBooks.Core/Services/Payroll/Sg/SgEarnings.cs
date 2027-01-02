using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>One employee's pay for a wage month, item by item, with the rates of pay it was worked out at.</summary>
/// <param name="WorkingDays">The month's working days on the employee's work pattern.</param>
/// <param name="HourlyBasic">The hourly basic rate overtime is paid on.</param>
/// <param name="DailyBasic">The daily basic rate rest day and public holiday work is paid at.</param>
/// <param name="DailyGross">The daily gross rate leave not taken is paid at.</param>
public sealed record SgMonthPay(IReadOnlyList<SgEarning> Earnings, decimal WorkingDays, decimal HourlyBasic, decimal DailyBasic, decimal DailyGross)
{
    public decimal Gross => Earnings.Sum(e => e.Amount);

    /// <summary>Ordinary wages: the items CPF counts as pay for the month's work.</summary>
    public decimal Ow => Earnings.Where(e => e.Cpf == SgCpfWage.Ordinary).Sum(e => e.Amount);

    /// <summary>Additional wages: the items CPF counts as bonuses and other pay not for one month's work.</summary>
    public decimal Aw => Earnings.Where(e => e.Cpf == SgCpfWage.Additional).Sum(e => e.Amount);
}

/// <summary>Turns an employee's salary, the hours and days entered for the month and its one-off amounts into the month's earnings, by MOM's formulas.</summary>
public static class SgEarnings
{
    private static readonly IReadOnlyList<SgPayItem> DefaultItems = SgPayItem.Defaults();

    /// <param name="earlierThisWageMonth">The employee's lines from other runs for the same wage month, whose salary isn't paid again.</param>
    public static SgMonthPay For(SgPayInput input, IReadOnlyList<SgPayLine> earlierThisWageMonth)
    {
        Employee employee = input.Employee;
        SgEmployee sg = employee.Sg ?? new SgEmployee();
        SgPayLine entered = input.Line.Sg ?? new SgPayLine();
        SgEmploymentActRates ea = input.Rates.EmploymentAct;
        IReadOnlyList<SgPayItem> items = Items(input.Setup);
        DateTime month = new(input.WageMonth.Year, input.WageMonth.Month, 1);
        decimal workingDays = SgWorkCalendar.WorkingDays(sg.WorkWeek, sg.RestDay, month, input.Rates.Holidays);
        var earnings = new List<SgEarning>();

        decimal hourlyBasic, dailyBasic, dailyGross;
        if (employee.PayType == PayType.Hourly)
        {
            hourlyBasic = employee.PayRate;
            decimal hoursAWeek = employee.StandardHoursPerWeek is { } usual && usual > 0m ? usual : ea.HoursPerWeek;
            dailyBasic = dailyGross = Cents(employee.PayRate * hoursAWeek / SgWorkCalendar.DaysAWeek(sg.WorkWeek));
            if (entered.Hours != 0m)
                earnings.Add(Earning(ItemFor(items, SgItemRole.Basic), entered.Hours, employee.PayRate, Cents(entered.Hours * employee.PayRate)));
        }
        else
        {
            (DateTime from, DateTime to) = Employed(employee, month);
            SgSalary? salary = SalaryOn(sg, to >= from ? to : month.AddMonths(1).AddDays(-1));
            decimal monthlyBasic = Sum(salary, items, i => i.Role == SgItemRole.Basic);
            decimal grossRate = Sum(salary, items, i => i.InGrossRate);
            hourlyBasic = SgEmploymentAct.HourlyBasic(ea, monthlyBasic, sg.Workman);
            dailyBasic = SgEmploymentAct.DailyRate(monthlyBasic, sg.WorkWeek);
            dailyGross = SgEmploymentAct.DailyRate(grossRate, sg.WorkWeek);
            AddSalary(input, sg, entered, items, earnings, from, to, workingDays, earlierThisWageMonth);
        }

        if (entered.OvertimeHours != 0m)
        {
            earnings.Add(Earning(ItemFor(items, SgItemRole.Overtime), entered.OvertimeHours, Cents(hourlyBasic * ea.OvertimeMultiplier),
                SgEmploymentAct.OvertimePay(ea, hourlyBasic, entered.OvertimeHours)));
        }

        SgRestDays rest = entered.RestDays;
        decimal restDayPays = 2m * rest.EmployerFull + rest.EmployerHalf + rest.EmployeeFull + 0.5m * rest.EmployeeHalf;
        if (restDayPays != 0m)
            earnings.Add(Earning(ItemFor(items, SgItemRole.RestDay), restDayPays, dailyBasic, SgEmploymentAct.RestDayPay(dailyBasic, rest)));

        if (entered.HolidaysWorked != 0m)
            earnings.Add(Earning(ItemFor(items, SgItemRole.PublicHoliday), entered.HolidaysWorked, dailyBasic, SgEmploymentAct.HolidayPay(dailyBasic, entered.HolidaysWorked)));

        if (entered.LeaveNotTakenDays != 0m)
            earnings.Add(Earning(ItemFor(items, SgItemRole.LeaveNotTaken), entered.LeaveNotTakenDays, dailyGross, Cents(dailyGross * entered.LeaveNotTakenDays)));

        foreach (SgEarning oneOff in entered.OneOffs)
        {
            SgPayItem item = Item(items, oneOff.ItemId);
            decimal rate = item.PaidAs switch
            {
                SgPaidAs.OvertimeHours => Cents(hourlyBasic * ea.OvertimeMultiplier),
                SgPaidAs.DaysDailyBasic => dailyBasic,
                SgPaidAs.DaysDailyGross => dailyGross,
                _ => oneOff.Rate,
            };
            decimal amount = oneOff.Quantity != 0m && rate != 0m ? Cents(oneOff.Quantity * rate) : oneOff.Amount;
            if (amount != 0m)
                earnings.Add(Earning(item, oneOff.Quantity, rate, amount));
        }

        return new SgMonthPay(earnings, workingDays, hourlyBasic, dailyBasic, dailyGross);
    }

    /// <summary>The setup's pay items, or the built-in ones when the setup has none yet.</summary>
    public static IReadOnlyList<SgPayItem> Items(SgPayrollSetup setup) => setup.PayItems.Count > 0 ? setup.PayItems : DefaultItems;

    /// <summary>The salary in force on the day: the latest one starting on or before it.</summary>
    public static SgSalary? SalaryOn(SgEmployee sg, DateTime day) =>
        sg.Salaries.Where(s => s.From.Date <= day.Date).MaxBy(s => s.From);

    /// <summary>The employee's last day: the end date, or the leaving's last day; null for someone staying.</summary>
    public static DateTime? LastDay(Employee employee) => employee.EndDate?.Date ?? employee.Sg?.Leaving?.LastDay.Date;

    /// <summary>The days of the wage month between the employee's start and last days; the end is before the start when none are.</summary>
    public static (DateTime From, DateTime To) Employed(Employee employee, DateTime wageMonth)
    {
        var first = new DateTime(wageMonth.Year, wageMonth.Month, 1);
        DateTime last = first.AddMonths(1).AddDays(-1);
        DateTime from = employee.StartDate?.Date is { } started && started > first ? started : first;
        DateTime to = LastDay(employee) is { } left && left < last ? left : last;
        return (from, to);
    }

    // A raise inside the month pays each part of the month's working days at the salary in force then, and days typed in take the same share of each part.
    private static void AddSalary(SgPayInput input, SgEmployee sg, SgPayLine entered, IReadOnlyList<SgPayItem> items, List<SgEarning> earnings,
        DateTime from, DateTime to, decimal workingDays, IReadOnlyList<SgPayLine> earlierThisWageMonth)
    {
        if (to < from || workingDays <= 0m)
            return;

        var parts = new List<(SgSalary Salary, decimal Days)>();
        List<DateTime> starts = [from, .. sg.Salaries.Select(s => s.From.Date).Where(d => d > from && d <= to).Distinct().Order()];
        for (int i = 0; i < starts.Count; i++)
        {
            DateTime end = i + 1 < starts.Count ? starts[i + 1].AddDays(-1) : to;
            if (SalaryOn(sg, starts[i]) is { } salary)
                parts.Add((salary, SgWorkCalendar.WorkingDaysBetween(sg.WorkWeek, sg.RestDay, starts[i], end, input.Rates.Holidays)));
        }

        decimal employedDays = parts.Sum(p => p.Days);
        if (parts.Count == 0 || employedDays <= 0m)
            return;

        decimal daysWorked = entered.DaysWorked is { } typed ? Math.Clamp(typed, 0m, workingDays) : employedDays;
        IEnumerable<string> order = parts[^1].Salary.Items.Concat(parts.SelectMany(p => p.Salary.Items)).Select(i => i.ItemId).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string id in order.ToList())
        {
            decimal exact = parts.Sum(p => p.Salary.Items.Where(i => Same(i.ItemId, id)).Sum(i => i.MonthlyAmount) * p.Days) * daysWorked / (employedDays * workingDays);
            // A later run in the wage month pays only what the month's salary still owes after the earlier runs.
            decimal paidBefore = earlierThisWageMonth.SelectMany(l => l.Earnings).Where(e => Same(e.ItemId, id)).Sum(e => e.Amount);
            decimal amount = Math.Max(0m, Cents(exact) - paidBefore);
            if (amount != 0m)
            {
                decimal rate = parts[^1].Salary.Items.Where(i => Same(i.ItemId, id)).Sum(i => i.MonthlyAmount);
                earnings.Add(Earning(Item(items, id), 0m, rate, amount));
            }
        }
    }

    private static decimal Sum(SgSalary? salary, IReadOnlyList<SgPayItem> items, Func<SgPayItem, bool> counts) =>
        salary?.Items.Where(i => counts(Item(items, i.ItemId))).Sum(i => i.MonthlyAmount) ?? 0m;

    private static SgPayItem ItemFor(IReadOnlyList<SgPayItem> items, SgItemRole role) =>
        items.FirstOrDefault(i => i.Role == role) ?? DefaultItems.First(i => i.Role == role);

    private static SgPayItem Item(IReadOnlyList<SgPayItem> items, string id) =>
        items.FirstOrDefault(i => Same(i.Id, id))
        ?? DefaultItems.FirstOrDefault(i => Same(i.Id, id))
        ?? throw new SgPayrollNotSupportedException($"the pay item '{id}' is no longer in payroll setup");

    private static SgEarning Earning(SgPayItem item, decimal quantity, decimal rate, decimal amount) => new()
    {
        ItemId = item.Id,
        Name = item.Name,
        Role = item.Role,
        Cpf = item.Cpf,
        Ir8aBox = item.Ir8aBox,
        Quantity = quantity,
        Rate = rate,
        Amount = amount,
    };

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
