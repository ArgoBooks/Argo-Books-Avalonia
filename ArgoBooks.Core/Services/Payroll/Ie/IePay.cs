using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>An earlier pay of the employee with the day it was paid, which sick days, leave taken and the 13-week averages go by.</summary>
public sealed record IeDatedLine(DateTime PayDate, IePayLine Line)
{
    /// <summary>The employee's Irish lines from every run past draft, oldest first; a void's reversal carries negative amounts, so a voided pay counts for nothing.</summary>
    public static IReadOnlyList<IeDatedLine> For(IEnumerable<PayRun> runs, string employeeId) =>
    [
        .. runs.Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId && l.Ie != null).Select(l => new IeDatedLine(r.PayDate, l.Ie!)))
            .OrderBy(d => d.PayDate),
    ];
}

/// <summary>What one employee's pay for a period is worked out from.</summary>
/// <param name="Entered">The line holding what was entered: days paid, hours, overtime hours, other pay, sick days, untaken leave and whether it is the final pay.</param>
/// <param name="PeriodStart">The pay period's first day, which part periods and the 13-week averages count from.</param>
/// <param name="PeriodEnd">The pay period's last day.</param>
/// <param name="PayDate">The day the pay is available, which sets the employee's age for the minimum wage and the year sick days are counted in.</param>
public sealed record IePayRequest(Employee Employee, IePayLine Entered, PayFrequency Frequency, DateTime PeriodStart, DateTime PeriodEnd, DateTime PayDate, IePayrollRateTable Rates)
{
    /// <summary>The period's benefits in kind, whose values are notional pay.</summary>
    public IReadOnlyList<IeBenefitLine> Benefits { get; init; } = [];

    /// <summary>The employee's pension contributions that come off pay for income tax under the net pay arrangement.</summary>
    public decimal PensionRelief { get; init; }

    /// <summary>The employee's recorded pays before this one, for the sick days used this year and the 13-week averages of varying pay.</summary>
    public IReadOnlyList<IeDatedLine> EarlierLines { get; init; } = [];

    /// <summary>The request for the engine's input, over the run's period, with no benefits, pension relief or earlier lines yet.</summary>
    public static IePayRequest For(IePayInput input) =>
        new(input.Employee, input.Line.Ie ?? new IePayLine(), input.Frequency, input.Run.PeriodStart, input.Run.PeriodEnd, input.PayDate, input.Rates);
}

/// <summary>A tax-free payment entered in Other pay, as Enhanced Reporting reports it.</summary>
/// <param name="Days">The days a remote working allowance is paid for.</param>
/// <param name="Amount">The tax-free part of what was paid.</param>
public sealed record IeTaxFreeItem(IeOtherPayKind Kind, IeTravelCategory? Category, decimal Days, decimal Amount, string Description);

/// <summary>One employee's pay for a period: the payslip's pay lines, the deductions entered, the four pay figures and the rates they were worked out at.</summary>
public sealed record IePayFigures
{
    /// <summary>Every pay line: cash pay, tax-free allowances (the kinds IePay.IsTaxFree names) and benefits as notional pay.</summary>
    public IReadOnlyList<IePayItemLine> Items { get; init; } = [];

    /// <summary>Salary sacrifices, which come off the pay figures and the net pay, and deductions after tax, which come off the net pay only.</summary>
    public IReadOnlyList<IeDeductionLine> Deductions { get; init; } = [];

    /// <summary>The employee's pension contributions that come off pay for income tax under the net pay arrangement.</summary>
    public decimal PensionRelief { get; init; }

    /// <summary>The period's working days, which a part period's salary is shared over.</summary>
    public decimal WorkingDays { get; init; }

    /// <summary>The working days of salary paid: as typed, or the days employed less the sick days; zero for hourly staff.</summary>
    public decimal DaysPaid { get; init; }

    /// <summary>A whole period's salary at the salary in force on the last day employed in the period; zero for hourly staff.</summary>
    public decimal PeriodSalary { get; init; }

    /// <summary>The hourly rate: an hourly employee's own, or a salaried one's yearly salary over 52 over the contracted hours, unrounded.</summary>
    public decimal HourlyRate { get; init; }

    /// <summary>The hourly rate overtime is paid at; zero when a salaried employee has neither an overtime rate nor contracted hours.</summary>
    public decimal OvertimeRate { get; init; }

    /// <summary>The normal week's pay holiday pay in advance and public holiday pay go by.</summary>
    public decimal WeekPay { get; init; }

    /// <summary>The weeks holiday pay in advance covers, whose credits, cut-offs and PRSI weeks are added; zero on a final pay.</summary>
    public decimal HolidayWeeks { get; init; }

    public decimal SickDays { get; init; }

    /// <summary>A statutory sick day's pay.</summary>
    public decimal SickDailyRate { get; init; }

    public decimal UntakenLeaveDays { get; init; }

    /// <summary>The day's pay untaken leave is paid at.</summary>
    public decimal UntakenLeaveRate { get; init; }

    /// <summary>The insurable weeks untaken leave adds, its days in whole weeks rounded up and at least one when it is paid.</summary>
    public int UntakenLeaveWeeks { get; init; }

    /// <summary>The hourly rate against the minimum wage; null when no hourly rate is known or nothing was worked.</summary>
    public IeMinimumWageCheck? MinimumWage { get; init; }

    /// <summary>Review notes: statutory sick pay past 5 days or before 13 weeks, a rate below the minimum wage, overtime with no rate.</summary>
    public IReadOnlyList<IeNote> Notes { get; init; } = [];

    /// <summary>The taxable pay that is paid out, before deductions.</summary>
    public decimal CashPay => Items.Where(i => !i.IsNotional && !IePay.IsTaxFree(i)).Sum(i => i.Amount);

    public decimal NotionalPay => Items.Where(i => i.IsNotional).Sum(i => i.Amount);

    /// <summary>The tax-free allowances paid out with the pay, which are in no pay figure but add to the net pay.</summary>
    public decimal TaxFree => Items.Where(IePay.IsTaxFree).Sum(i => i.Amount);

    /// <summary>Cash pay and notional pay, before pensions and salary sacrifice.</summary>
    public decimal GrossPay => CashPay + NotionalPay;

    public decimal SalarySacrifice => Deductions.Where(d => d.Kind == IeOtherPayKind.SalarySacrifice).Sum(d => d.Amount);

    /// <summary>The deductions after tax: advances, loans, union fees and the rest.</summary>
    public decimal OtherDeductions => Deductions.Where(d => d.Kind != IeOtherPayKind.SalarySacrifice).Sum(d => d.Amount);

    public decimal PayForIncomeTax => GrossPay - PensionRelief - SalarySacrifice;

    public decimal PayForUsc => GrossPay - SalarySacrifice;

    /// <summary>The pay both shares of PRSI are charged on.</summary>
    public decimal PayForPrsi => GrossPay - SalarySacrifice;

    public decimal UntakenLeavePay => Items.Where(i => i.Kind == IePayItemKind.UntakenLeave).Sum(i => i.Amount);

    /// <summary>The figures with the benefits' notional pay lines in place of any there were.</summary>
    public IePayFigures WithBenefits(IEnumerable<IeBenefitLine> benefits) =>
        this with { Items = [.. Items.Where(i => !i.IsNotional), .. IePay.BenefitItems(benefits)] };

    public IePayFigures WithPensionRelief(decimal relief) => this with { PensionRelief = relief };

    /// <summary>Writes the pay lines, the deductions, the working days and the pay figures onto the line, leaving what was entered as it was.</summary>
    public void ApplyTo(IePayLine line)
    {
        line.WorkingDays = WorkingDays;
        line.Items = [.. Items.Select(i => new IePayItemLine { Kind = i.Kind, Name = i.Name, Amount = i.Amount, IsNotional = i.IsNotional })];
        line.Deductions = [.. Deductions.Select(d => new IeDeductionLine { Kind = d.Kind, Name = d.Name, Amount = d.Amount })];
        line.CashPay = CashPay;
        line.NotionalPay = NotionalPay;
        line.GrossPay = GrossPay;
        line.PayForIncomeTax = PayForIncomeTax;
        line.PayForUsc = PayForUsc;
        line.PayForPrsi = PayForPrsi;
    }
}

/// <summary>Turns an employee's dated salary or hourly rate and what was entered for a period into its pay lines and the four pay figures.</summary>
public static class IePay
{
    public const string BasicPay = "Basic pay";
    public const string Overtime = "Overtime";
    public const string Bonus = "Bonus";
    public const string Commission = "Commission";
    public const string BackPay = "Back pay";
    public const string HolidayPayInAdvance = "Holiday pay in advance";
    public const string SickPay = "Sick pay";
    public const string PublicHolidayPay = "Public holiday pay";
    public const string RemoteWorking = "Remote working allowance";
    public const string RemoteWorkingTaxed = "Remote working allowance above the tax-free amount";
    public const string TravelAndSubsistence = "Travel and subsistence";
    public const string UntakenLeave = "Annual leave not taken";
    public const string OtherPay = "Other pay";
    public const string TravelPassSacrifice = "Salary sacrifice: travel pass";
    public const string CycleToWorkSacrifice = "Salary sacrifice: cycle to work scheme";
    public const string AdvanceRepaid = "Advance repaid";
    public const string LoanRepayment = "Loan repayment";
    public const string UnionFee = "Union fee";
    public const string OtherDeduction = "Other deduction";

    // Ireland sets no overtime premium in law, so time and a half is only the default the employee window can change.
    private const decimal OvertimeMultiplier = 1.5m;

    public static IePayFigures Work(IePayRequest request)
    {
        if (!IeFrequencies.IsIrish(request.Frequency))
            throw new NotSupportedException($"Irish payroll has no {request.Frequency} pay.");

        Employee employee = request.Employee;
        IeEmployee? ie = employee.Ie;
        IePayLine entered = request.Entered;
        IePayrollRateTable rates = request.Rates;
        IReadOnlyList<IeDatedLine> earlier = request.EarlierLines;
        bool hourly = employee.PayType == PayType.Hourly;
        int periods = request.Frequency.PeriodsPerYear();
        decimal daysAWeek = DaysAWeek(ie);

        (DateTime From, DateTime To)? employed = IeWorkCalendar.Employed(request.PeriodStart, request.PeriodEnd, employee.StartDate, IeWorkCalendar.LastDay(employee));
        DateTime firstDay = employed?.From ?? request.PeriodStart.Date;
        DateTime rateDay = employed?.To ?? request.PeriodEnd.Date;
        decimal rate = RateOn(employee, rateDay);
        decimal workingDays = IeWorkCalendar.WorkingDays(request.PeriodStart, request.PeriodEnd, daysAWeek);
        decimal hourlyRate = hourly ? rate : SalariedHourly(rate, ie?.ContractedHoursPerWeek);
        decimal overtimeRate = OvertimeRateOn(employee, rateDay);
        decimal weekPay = IeLeave.WeekPay(employee, rateDay, earlier);
        // An hourly employee with no contracted hours and no earlier pay has only this period's hours to go by.
        if (weekPay == 0m && hourly && workingDays > 0m)
            weekPay = Cents(entered.Hours * rate * daysAWeek / workingDays);

        decimal sickDays = IeSickPay.DaysOn(entered);
        decimal sickRate = SickDailyRate(employee, entered, firstDay, earlier, rates.Wages.SickPay, hourly, rate, workingDays);

        var items = new List<IePayItemLine>();
        var deductions = new List<IeDeductionLine>();
        var notes = new List<IeNote>();

        decimal periodSalary = 0m, daysPaid = 0m;
        if (hourly)
        {
            AddItem(items, IePayItemKind.Hours, BasicPay, Cents(entered.Hours * rate));
        }
        else
        {
            periodSalary = Cents(rate / periods);
            decimal employedDays = employed is { } span ? IeWorkCalendar.WorkingDays(span.From, span.To, daysAWeek) : 0m;
            daysPaid = entered.DaysPaid is { } typed ? Math.Clamp(typed, 0m, workingDays) : Math.Max(0m, employedDays - sickDays);
            AddItem(items, IePayItemKind.Salary, BasicPay, Salary(employee, periods, employed, workingDays, employedDays, daysPaid, daysAWeek, rateDay));
        }

        if (entered.OvertimeHours != 0m)
        {
            if (overtimeRate > 0m)
                AddItem(items, IePayItemKind.Overtime, Overtime, Cents(entered.OvertimeHours * overtimeRate));
            else
                notes.Add(new IeNote(IeNoteKind.OvertimeWithoutRate, employee.Id, Blocks: true, Amount: entered.OvertimeHours));
        }

        decimal holidayWeeks = 0m;
        foreach (IeOtherPayItem item in entered.OtherPay)
        {
            string? described = string.IsNullOrWhiteSpace(item.Description) ? null : item.Description.Trim();
            switch (item.Kind)
            {
                case IeOtherPayKind.Bonus:
                    AddItem(items, IePayItemKind.Bonus, described ?? Bonus, item.Amount);
                    break;
                case IeOtherPayKind.Commission:
                    AddItem(items, IePayItemKind.Commission, described ?? Commission, item.Amount);
                    break;
                case IeOtherPayKind.BackPay:
                    AddItem(items, IePayItemKind.BackPay, described ?? BackPay, item.Amount);
                    break;
                case IeOtherPayKind.OtherPay:
                    AddItem(items, IePayItemKind.OtherPay, described ?? OtherPay, item.Amount);
                    break;
                case IeOtherPayKind.HolidayPayInAdvance:
                    AddItem(items, IePayItemKind.HolidayPayInAdvance, described ?? HolidayPayInAdvance, Given(item.Amount, item.Weeks * weekPay));
                    // A final pay pays untaken leave instead, so holiday pay on it carries no extra weeks.
                    if (!entered.IsFinal)
                        holidayWeeks += item.Weeks;
                    break;
                case IeOtherPayKind.SickPay:
                    AddItem(items, IePayItemKind.SickPay, described ?? SickPay, Given(item.Amount, item.Days * sickRate));
                    break;
                case IeOtherPayKind.PublicHolidayPay:
                    AddItem(items, IePayItemKind.PublicHolidayPay, described ?? PublicHolidayPay, Given(item.Amount, item.Days * IeLeave.PublicHolidayDayPay(weekPay, daysAWeek)));
                    break;
                case IeOtherPayKind.RemoteWorkingDays:
                {
                    decimal paid = Given(item.Amount, RemoteWorkingLimit(item, rates.Benefits));
                    decimal taxFree = TaxFreeRemoteWorking(item, rates.Benefits);
                    AddItem(items, IePayItemKind.RemoteWorking, described ?? RemoteWorking, taxFree);
                    AddItem(items, IePayItemKind.OtherPay, RemoteWorkingTaxed, paid - taxFree);
                    break;
                }
                case IeOtherPayKind.TravelAndSubsistence:
                    AddItem(items, IePayItemKind.TravelAndSubsistence, described ?? TravelAndSubsistence, item.Amount);
                    break;
                case IeOtherPayKind.SalarySacrifice:
                    AddDeduction(deductions, item.Kind, described ?? SacrificeName(item.Sacrifice), item.Amount);
                    break;
                case IeOtherPayKind.Advance:
                    AddDeduction(deductions, item.Kind, described ?? AdvanceRepaid, item.Amount);
                    break;
                case IeOtherPayKind.Loan:
                    AddDeduction(deductions, item.Kind, described ?? LoanRepayment, item.Amount);
                    break;
                case IeOtherPayKind.Union:
                    AddDeduction(deductions, item.Kind, described ?? UnionFee, item.Amount);
                    break;
                case IeOtherPayKind.OtherDeduction:
                    AddDeduction(deductions, item.Kind, described ?? OtherDeduction, item.Amount);
                    break;
            }
        }

        if (entered.SickDays != 0m && entered.OtherPay.All(o => o.Kind != IeOtherPayKind.SickPay))
            AddItem(items, IePayItemKind.SickPay, SickPay, Cents(entered.SickDays * sickRate));

        decimal untakenDays = entered.UntakenLeaveDays != 0m ? entered.UntakenLeaveDays
            : entered.IsFinal ? ie?.Leaving?.UntakenLeaveDays ?? 0m : 0m;
        decimal untakenRate = ie?.Leaving?.DailyRate ?? IeLeave.DailyRate(weekPay, daysAWeek);
        decimal untakenPay = Given(entered.UntakenLeavePay, untakenDays * untakenRate);
        AddItem(items, IePayItemKind.UntakenLeave, UntakenLeave, untakenPay);
        int untakenWeeks = untakenPay != 0m ? Math.Max(1, IeLeave.WeeksCovered(untakenDays, daysAWeek)) : 0;

        items.AddRange(BenefitItems(request.Benefits));

        if (sickDays != 0m)
            notes.AddRange(IeSickPay.Notes(employee.Id, IeSickPay.Check(employee, sickDays, firstDay, request.PayDate, earlier, rates.Wages.SickPay)));

        IeMinimumWageCheck? minimum = MinimumWage(employee, hourly, hourlyRate, entered.Hours, periods, request.PayDate, rates.Wages);
        if (minimum != null && IeMinimumWage.Note(employee.Id, minimum) is { } below)
            notes.Add(below);

        return new IePayFigures
        {
            Items = items,
            Deductions = deductions,
            PensionRelief = request.PensionRelief,
            WorkingDays = workingDays,
            DaysPaid = daysPaid,
            PeriodSalary = periodSalary,
            HourlyRate = hourlyRate,
            OvertimeRate = Math.Max(0m, overtimeRate),
            WeekPay = weekPay,
            HolidayWeeks = holidayWeeks,
            SickDays = sickDays,
            SickDailyRate = sickRate,
            UntakenLeaveDays = untakenDays,
            UntakenLeaveRate = untakenRate,
            UntakenLeaveWeeks = untakenWeeks,
            MinimumWage = minimum,
            Notes = notes,
        };
    }

    /// <summary>Remote working allowances and travel and subsistence are paid tax free and kept out of every pay figure.</summary>
    public static bool IsTaxFree(IePayItemLine item) => !item.IsNotional && item.Kind is IePayItemKind.RemoteWorking or IePayItemKind.TravelAndSubsistence;

    /// <summary>The tax-free payments among the items entered in Other pay, for the Enhanced Reporting file.</summary>
    public static IReadOnlyList<IeTaxFreeItem> TaxFreeItems(IEnumerable<IeOtherPayItem> otherPay, IeBenefitRates rates) =>
    [
        .. otherPay.Select(o => o.Kind switch
            {
                IeOtherPayKind.RemoteWorkingDays => new IeTaxFreeItem(o.Kind, null, o.Days, TaxFreeRemoteWorking(o, rates), o.Description),
                IeOtherPayKind.TravelAndSubsistence => new IeTaxFreeItem(o.Kind, o.Category, o.Days, o.Amount, o.Description),
                _ => null,
            })
            .OfType<IeTaxFreeItem>()
            .Where(t => t.Amount != 0m),
    ];

    /// <summary>The tax-free part of a remote working allowance: what was paid, up to the daily tax-free amount for each day.</summary>
    public static decimal TaxFreeRemoteWorking(IeOtherPayItem item, IeBenefitRates rates)
    {
        decimal limit = RemoteWorkingLimit(item, rates);
        decimal paid = Given(item.Amount, limit);
        return paid >= 0m ? Math.Min(paid, limit) : Math.Max(paid, -limit);
    }

    /// <summary>The salary or hourly rate in force on the day: the dated salaries, or the shared pay rate when none are entered.</summary>
    public static decimal RateOn(Employee employee, DateTime day) =>
        employee.Ie is { Salaries.Count: > 0 } ie ? ie.SalaryOn(day) : employee.PayRate;

    /// <summary>The working days a week, five unless the employee window says otherwise.</summary>
    public static decimal DaysAWeek(IeEmployee? ie) => ie is { WorkingDaysPerWeek: > 0m } set ? set.WorkingDaysPerWeek : 5m;

    /// <summary>The hourly rate overtime is paid at by default: one and a half times the hourly rate, or the employee window's own rate.</summary>
    public static decimal OvertimeRateOn(Employee employee, DateTime day)
    {
        if (employee.Ie?.OvertimeRate is { } own)
            return own;
        decimal rate = RateOn(employee, day);
        decimal hourly = employee.PayType == PayType.Hourly ? rate : SalariedHourly(rate, employee.Ie?.ContractedHoursPerWeek);
        return Cents(OvertimeMultiplier * hourly);
    }

    internal static IEnumerable<IePayItemLine> BenefitItems(IEnumerable<IeBenefitLine> benefits) =>
        benefits.Where(b => b.Amount != 0m).Select(b => new IePayItemLine { Kind = IePayItemKind.Benefit, Name = b.Name, Amount = b.Amount, IsNotional = true });

    private static decimal SalariedHourly(decimal yearly, decimal? contractedHoursPerWeek) =>
        contractedHoursPerWeek is { } hours && hours > 0m ? yearly / 52m / hours : 0m;

    // A raise inside the period pays each part of the employed days at the salary in force then, and days typed in take the same share of each part.
    private static decimal Salary(Employee employee, int periods, (DateTime From, DateTime To)? employed, decimal workingDays, decimal employedDays,
        decimal daysPaid, decimal daysAWeek, DateTime rateDay)
    {
        if (workingDays <= 0m || daysPaid <= 0m)
            return 0m;
        if (employed is not { } span || employedDays <= 0m)
            return Cents(Cents(RateOn(employee, rateDay) / periods) * daysPaid / workingDays);

        IEnumerable<DateTime> changes = employee.Ie?.Salaries.Select(s => s.From.Date).Where(d => d > span.From && d <= span.To) ?? [];
        List<DateTime> starts = [span.From, .. changes.Distinct().Order()];
        decimal weighted = 0m;
        for (int i = 0; i < starts.Count; i++)
        {
            DateTime end = i + 1 < starts.Count ? starts[i + 1].AddDays(-1) : span.To;
            weighted += Cents(RateOn(employee, starts[i]) / periods) * IeWorkCalendar.WorkingDays(starts[i], end, daysAWeek);
        }

        return Cents(weighted * daysPaid / (employedDays * workingDays));
    }

    private static decimal SickDailyRate(Employee employee, IePayLine entered, DateTime firstDay, IReadOnlyList<IeDatedLine> earlier, IeSickPayRates rates,
        bool hourly, decimal rate, decimal workingDays)
    {
        decimal normal = IeSickPay.NormalDailyPay(employee, firstDay, earlier, rates);
        // Varying pay with no earlier pay recorded falls back on this period's hours.
        if (normal == 0m && hourly && workingDays > 0m)
            normal = entered.Hours * rate / workingDays;
        return IeSickPay.DailyRate(normal, rates);
    }

    private static IeMinimumWageCheck? MinimumWage(Employee employee, bool hourly, decimal hourlyRate, decimal hours, int periods, DateTime payDate, IeWageRates rates)
    {
        if (hourlyRate <= 0m || (hourly && hours <= 0m))
            return null;
        IeEmployee? ie = employee.Ie;
        decimal hoursAWeek = ie?.ContractedHoursPerWeek is { } contracted && contracted > 0m ? contracted : hours * periods / 52m;
        return IeMinimumWage.Check(hourlyRate, hoursAWeek, ie?.Board ?? false, ie?.Lodging ?? false, ie?.DateOfBirth, payDate, rates);
    }

    private static decimal RemoteWorkingLimit(IeOtherPayItem item, IeBenefitRates rates) => Cents(item.Days * rates.RemoteWorkingDailyTaxFree);

    private static string SacrificeName(IeSacrificeKind? kind) => kind == IeSacrificeKind.CycleToWork ? CycleToWorkSacrifice : TravelPassSacrifice;

    /// <summary>The amount entered, or the worked-out amount to the cent when none was.</summary>
    private static decimal Given(decimal entered, decimal workedOut) => entered != 0m ? entered : Cents(workedOut);

    private static void AddItem(List<IePayItemLine> items, IePayItemKind kind, string name, decimal amount)
    {
        if (amount != 0m)
            items.Add(new IePayItemLine { Kind = kind, Name = name, Amount = amount });
    }

    private static void AddDeduction(List<IeDeductionLine> deductions, IeOtherPayKind kind, string name, decimal amount)
    {
        if (amount != 0m)
            deductions.Add(new IeDeductionLine { Kind = kind, Name = name, Amount = amount });
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
