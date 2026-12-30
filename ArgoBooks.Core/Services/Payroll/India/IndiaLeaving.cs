using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Length of service in whole years and months and the days left over, counting the last day.</summary>
public readonly record struct IndiaServiceLength(int Years, int Months, int Days);

/// <summary>The gratuity someone would get on leaving on a day, and why when none is due.</summary>
/// <param name="Years">The years paid for: completed years, and one more for a part year over six months.</param>
/// <param name="MinimumYears">The service the reason for leaving needs before gratuity is due.</param>
/// <param name="CodeWages">The monthly Code wages last drawn, which gratuity is worked out on.</param>
/// <param name="Capped">The amount was cut to the most one employee can be paid.</param>
public sealed record IndiaGratuityQuote(
    IndiaGratuityStatus Status, IndiaServiceLength Service, int Years, int MinimumYears, decimal CodeWages, decimal Amount, bool Capped)
{
    public bool IsDue => Status == IndiaGratuityStatus.Due && Amount > 0m;
}

/// <summary>The retrenchment compensation due to someone retrenched on a day, none before a year of service.</summary>
/// <param name="Years">The years paid for: completed years, and one more for a part year over six months.</param>
/// <param name="AveragePay">The average monthly Code wages of the complete calendar months before the month of leaving.</param>
public sealed record IndiaRetrenchmentQuote(IndiaServiceLength Service, int Years, decimal AveragePay, decimal Amount)
{
    public bool IsDue => Amount > 0m;
}

/// <summary>An employee's statutory bonus for an accounting year up to a day.</summary>
/// <param name="Wages">The bonus wages counted: each month's Code wages up to the calculation ceiling.</param>
/// <param name="Earned">The bonus on those wages at the percentage.</param>
/// <param name="Paid">Bonus for the year already paid, which the Code on Wages lets the employer take off.</param>
public sealed record IndiaBonusQuote(IndiaBonusStatus Status, string Year, decimal Wages, decimal Earned, decimal Paid, int DaysWorked)
{
    public decimal Owed => Status == IndiaBonusStatus.Eligible ? Math.Max(0m, Earned - Paid) : 0m;
}

/// <summary>The rules for statutory bonus, gratuity and when the final pay of someone leaving is due.</summary>
public static class IndiaLeaving
{
    /// <summary>The service from the joining day to the last day, both counted, so 1 June 2019 to 31 December 2026 is 7 years 7 months.</summary>
    public static IndiaServiceLength ServiceBetween(DateTime joined, DateTime lastDay)
    {
        DateTime start = joined.Date;
        DateTime end = lastDay.Date.AddDays(1);
        if (end <= start)
            return new IndiaServiceLength(0, 0, 0);

        int months = (end.Year - start.Year) * 12 + end.Month - start.Month;
        if (start.AddMonths(months) > end)
            months--;
        int days = (end - start.AddMonths(months)).Days;
        return new IndiaServiceLength(months / 12, months % 12, days);
    }

    /// <summary>Completed years, and one more when the part year is over six months.</summary>
    public static int GratuityYears(IndiaServiceLength service) =>
        service.Years + (service.Months > 6 || (service.Months == 6 && service.Days > 0) ? 1 : 0);

    /// <summary>The day final pay is due: within the working days after the last one for resigning, dismissal or retrenchment, otherwise by the monthly pay day of the next month.</summary>
    public static DateTime PayBy(DateTime lastDay, IndiaLeavingReason reason, IndiaWorkingDays workingDays, IndiaLeavingRules rules)
    {
        if (reason is IndiaLeavingReason.Resigned or IndiaLeavingReason.Dismissed or IndiaLeavingReason.Retrenched)
        {
            DateTime day = lastDay.Date;
            for (int counted = 0; counted < rules.FinalPayWorkingDays;)
            {
                day = day.AddDays(1);
                if (IsWorkingDay(day, workingDays))
                    counted++;
            }

            return day;
        }

        DateTime next = new DateTime(lastDay.Year, lastDay.Month, 1).AddMonths(1);
        return next.AddDays(Math.Max(1, rules.MonthlyPayByDay) - 1);
    }

    public static bool IsWorkingDay(DateTime day, IndiaWorkingDays workingDays) => workingDays switch
    {
        IndiaWorkingDays.MondayToFriday => day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday),
        IndiaWorkingDays.MondayToSaturday => day.DayOfWeek != DayOfWeek.Sunday,
        _ => true,
    };

    /// <summary>The most people employed on any one day between the two dates, which is the test the Codes set for bonus and gratuity.</summary>
    public static int StaffOnAnyDay(CompanyData data, DateTime from, DateTime to)
    {
        // The headcount only rises on a joining day, so the first day and each joining day after it are the only days to count.
        IEnumerable<DateTime> days = data.Employees
            .Select(e => e.StartDate?.Date)
            .Where(d => d is { } joined && joined > from.Date && joined <= to.Date)
            .Select(d => d!.Value)
            .Append(from.Date);
        return days.Max(day => data.Employees.Count(e => EmployedOn(e, day)));
    }

    public static bool EmployedOn(Employee employee, DateTime day) =>
        (employee.StartDate is not { } joined || joined.Date <= day.Date) && (employee.EndDate is not { } left || left.Date >= day.Date);

    /// <summary>The monthly Code wages of the salary in force on the day.</summary>
    public static decimal MonthlyCodeWages(Employee employee, IndiaPayrollSetup setup, IndiaPayrollRateTable rates, DateTime day) =>
        employee.India?.SalaryOn(day) is { } salary
            ? IndiaEmployeeFigures.CodeWages(salary.Components, setup, rates).Wages
            : employee.GrossPerPeriod();

    /// <summary>The monthly gross of the salary in force on the day.</summary>
    public static decimal MonthlyGross(Employee employee, DateTime day) =>
        employee.India?.SalaryOn(day) is { } salary ? salary.Components.Sum(c => c.Amount) : employee.GrossPerPeriod();

    /// <summary>The gratuity due on leaving on the day; with no reason given, what would be due on resigning.</summary>
    public static IndiaGratuityQuote Gratuity(CompanyData data, Employee employee, IndiaPayrollRateTable rates, DateTime lastDay,
        IndiaLeavingReason reason = IndiaLeavingReason.Resigned, bool misconduct = false)
    {
        IndiaLeavingRules rules = rates.Leaving;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        IndiaServiceLength service = employee.StartDate is { } joined ? ServiceBetween(joined, lastDay) : new IndiaServiceLength(0, 0, 0);
        int years = GratuityYears(service);
        int minimum = reason is IndiaLeavingReason.Death or IndiaLeavingReason.Disablement ? 0
            : employee.India?.Employment == IndiaEmploymentKind.FixedTerm || reason == IndiaLeavingReason.ContractEnded ? rules.GratuityFixedTermYears
            : rules.GratuityMinimumYears;
        decimal codeWages = MonthlyCodeWages(employee, setup, rates, lastDay);

        if (!GratuityApplies(data, setup, rules, lastDay))
            return new IndiaGratuityQuote(IndiaGratuityStatus.Off, service, years, minimum, codeWages, 0m, false);
        if (misconduct)
            return new IndiaGratuityQuote(IndiaGratuityStatus.Forfeited, service, years, minimum, codeWages, 0m, false);
        if (service.Years < minimum || years == 0)
            return new IndiaGratuityQuote(IndiaGratuityStatus.TooSoon, service, years, minimum, codeWages, 0m, false);

        decimal amount = IndiaWages.Rupees(codeWages * rules.GratuityDaysPerYear / rules.GratuityDaysPerMonth * years);
        bool capped = rules.GratuityCeiling > 0m && amount > rules.GratuityCeiling;
        return new IndiaGratuityQuote(IndiaGratuityStatus.Due, service, years, minimum, codeWages, capped ? rules.GratuityCeiling : amount, capped);
    }

    /// <summary>Whether the business pays gratuity: by choice, or because it had enough staff on a day of the twelve months before.</summary>
    public static bool GratuityApplies(CompanyData data, IndiaPayrollSetup setup, IndiaLeavingRules rules, DateTime day) =>
        setup.Gratuity || GratuityRequired(data, rules, day);

    public static bool GratuityRequired(CompanyData data, IndiaLeavingRules rules, DateTime day) =>
        rules.GratuityRequiredAtStaff > 0 && StaffOnAnyDay(data, day.Date.AddYears(-1).AddDays(1), day) >= rules.GratuityRequiredAtStaff;

    /// <summary>Whether the business pays bonus for the accounting year: by choice, or because it had enough staff on a day of it.</summary>
    public static bool BonusApplies(CompanyData data, IndiaPayrollSetup setup, IndiaLeavingRules rules, DateTime day) =>
        setup.Bonus || BonusRequired(data, rules, day);

    public static bool BonusRequired(CompanyData data, IndiaLeavingRules rules, DateTime day) =>
        rules.BonusRequiredAtStaff > 0 && StaffOnAnyDay(data, IndiaTaxYear.Start(day), day) >= rules.BonusRequiredAtStaff;

    /// <summary>The Code's lowest bonus, 8⅓% of wages, which is exactly a twelfth.</summary>
    public const decimal OneTwelfthPercent = 100m / 12m;

    /// <summary>The percentage as the Code means it, so a figure that rounds to 8.33 is its 8⅓%.</summary>
    public static decimal ExactBonusPercent(decimal percent) => Math.Round(percent, 2) == 8.33m ? OneTwelfthPercent : percent;

    /// <summary>The bonus on the wages at the percentage in whole rupees, a twelfth of the wages at the Code's 8⅓%.</summary>
    public static decimal BonusOn(decimal wages, decimal percent) =>
        IndiaWages.Rupees(ExactBonusPercent(percent) == OneTwelfthPercent ? wages / 12m : wages * percent / 100m);

    /// <summary>The last day bonus for the accounting year the day falls in can be paid.</summary>
    public static DateTime BonusPayBy(DateTime day, IndiaLeavingRules rules) =>
        IndiaTaxYear.End(day).AddDays(1).AddMonths(rules.BonusPayWithinMonths).AddDays(-1);

    /// <summary>The bonus for the accounting year the day falls in, on recorded pay up to the day plus a line not yet recorded.</summary>
    public static IndiaBonusQuote Bonus(CompanyData data, Employee employee, IndiaPayrollRateTable rates, DateTime through, decimal percent,
        bool misconduct = false, IndiaPayLine? pending = null)
    {
        IndiaLeavingRules rules = rates.Leaving;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        DateTime yearStart = IndiaTaxYear.Start(through);
        DateTime lastMonth = new(through.Year, through.Month, 1);
        string year = IndiaTaxYear.Label(through);

        List<PayRunLine> lines = [.. data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id && l.India is { } india
                                                && india.WageMonth >= yearStart && india.WageMonth <= lastMonth))];

        // Reversals carry negative wages in the same month, so netting each month first leaves a voided run counting for nothing.
        var byMonth = lines.GroupBy(l => l.India!.WageMonth).ToDictionary(g => g.Key, g => g.Sum(l => l.India!.CodeWages));
        if (pending is { WageMonth: var month } && month >= yearStart && month <= lastMonth)
            byMonth[month] = byMonth.GetValueOrDefault(month) + pending.CodeWages;

        // A month paid before the books began has only its gross kept, so its Code wages are the salary's, cut in proportion when less was paid.
        foreach (IndiaEarlierMonth before in employee.India?.TaxYear(year)?.PaidBeforeArgo ?? [])
        {
            DateTime beforeMonth = new(before.Month.Year, before.Month.Month, 1);
            if (beforeMonth < yearStart || beforeMonth > lastMonth || byMonth.ContainsKey(beforeMonth))
                continue;
            DateTime monthEnd = beforeMonth.AddMonths(1).AddDays(-1);
            decimal monthly = MonthlyCodeWages(employee, setup, rates, monthEnd);
            decimal monthlyGross = MonthlyGross(employee, monthEnd);
            byMonth[beforeMonth] = monthlyGross > 0m ? Math.Min(monthly, IndiaWages.Rupees(monthly * before.Gross / monthlyGross)) : Math.Min(monthly, before.Gross);
        }

        decimal cap = Math.Max(rules.BonusCalculationCeiling, setup.MinimumWage ?? 0m);
        decimal wages = 0m;
        bool anyWithin = false;
        foreach ((DateTime wageMonth, decimal codeWages) in byMonth)
        {
            DateTime monthEnd = wageMonth.AddMonths(1).AddDays(-1);
            DateTime rateDay = monthEnd < through.Date ? monthEnd : through.Date;
            if (MonthlyCodeWages(employee, setup, rates, rateDay) > rules.BonusWageCeiling)
                continue;
            anyWithin = true;
            wages += Math.Min(Math.Max(0m, codeWages), cap);
        }

        decimal paid = PaidFor(data, employee.Id, year);
        int days = DaysWorked(employee, lines, pending, yearStart, through);
        decimal earned = BonusOn(wages, percent);

        IndiaBonusStatus status;
        if (!BonusApplies(data, setup, rules, through))
            status = IndiaBonusStatus.Off;
        else if (misconduct)
            status = IndiaBonusStatus.Disqualified;
        else if (!anyWithin && MonthlyCodeWages(employee, setup, rates, through) > rules.BonusWageCeiling)
            status = IndiaBonusStatus.WagesOver;
        else if (days < rules.BonusMinimumDays)
            status = IndiaBonusStatus.TooFewDays;
        else
            status = IndiaBonusStatus.Eligible;

        return status == IndiaBonusStatus.Eligible
            ? new IndiaBonusQuote(status, year, wages, earned, paid, days)
            : new IndiaBonusQuote(status, year, 0m, 0m, paid, days);
    }

    /// <summary>Statutory bonus for the accounting year already paid: pay run bonuses marked for it and a final settlement's bonus.</summary>
    public static decimal PaidFor(CompanyData data, string employeeId, string year) =>
        data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employeeId))
            .Sum(l => (l.India?.BonusYear == year ? l.Bonus : 0m)
                      + (l.India?.Settlement is { } s && IndiaTaxYear.Label(s.LastWorkingDay) == year
                          ? l.India.Earnings.Where(e => e.ComponentId == IndiaSalaryComponent.SettlementBonusId).Sum(e => e.Amount)
                          : 0m)
                      + (l.India is { Settlement.PreviousBonusYear: { } previous } india && previous == year
                          ? india.Earnings.Where(e => e.ComponentId == IndiaSalaryComponent.SettlementPreviousBonusId).Sum(e => e.Amount)
                          : 0m));

    // Days employed in the accounting year up to the day, less the days without pay recorded, so staff paid before the books began still count.
    private static int DaysWorked(Employee employee, List<PayRunLine> lines, IndiaPayLine? pending, DateTime yearStart, DateTime through)
    {
        DateTime from = employee.StartDate?.Date is { } joined && joined > yearStart ? joined : yearStart;
        DateTime to = employee.EndDate?.Date is { } left && left < through.Date ? left : through.Date;
        if (to < from)
            return 0;
        decimal unpaid = lines.Sum(l => l.India!.DaysWithoutPay * (l.GrossPay < 0m ? -1m : 1m)) + (pending?.DaysWithoutPay ?? 0m);
        return Math.Max(0, (int)Math.Floor((to - from).Days + 1 - unpaid));
    }

    /// <summary>The average monthly basic pay and dearness allowance over the ten months before the month of leaving, which the tax-free parts are worked out on.</summary>
    public static decimal AverageSalary(Employee employee, IndiaPayrollSetup setup, DateTime lastDay, int months)
    {
        if (months <= 0)
            return 0m;
        DateTime first = new DateTime(lastDay.Year, lastDay.Month, 1).AddMonths(-months);
        decimal total = 0m;
        for (int i = 0; i < months; i++)
        {
            DateTime month = first.AddMonths(i);
            total += employee.India?.SalaryOn(month.AddMonths(1).AddDays(-1)) is { } salary
                ? salary.Components.Where(c => (setup.Component(c.ComponentId)?.CodeWages ?? DefaultTreatment(c.ComponentId)).IsBasicPay()).Sum(c => c.Amount)
                : employee.GrossPerPeriod();
        }

        return total / months;
    }

    /// <summary>The part of a gratuity free of income tax: under the gratuity law, 15 days of basic pay and dearness allowance for each year counted, and otherwise half a month's average salary for each completed year.</summary>
    public static decimal GratuityTaxFree(CompanyData data, Employee employee, IndiaPayrollRateTable rates, DateTime lastDay, decimal gratuity)
    {
        if (gratuity <= 0m)
            return 0m;
        IndiaLeavingRules rules = rates.Leaving;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        decimal limit = rules.GratuityTaxFreeLimit > 0m ? rules.GratuityTaxFreeLimit : gratuity;
        IndiaServiceLength service = employee.StartDate is { } joined ? ServiceBetween(joined, lastDay) : new IndiaServiceLength(0, 0, 0);

        // The Income-tax Act still measures the covered part on the old gratuity law's wages, basic pay and dearness allowance, which Code wages can exceed.
        decimal byService = GratuityRequired(data, rules, lastDay) && rules.GratuityDaysPerMonth > 0m
            ? IndiaWages.Rupees(BasicAndDearness(employee, setup, lastDay) * rules.GratuityDaysPerYear / rules.GratuityDaysPerMonth * GratuityYears(service))
            : IndiaWages.Rupees(AverageSalary(employee, setup, lastDay, rules.LeaveTaxFreeMonths) / 2m * service.Years);
        return Math.Max(0m, Math.Min(gratuity, Math.Min(limit, byService)));
    }

    /// <summary>The monthly basic pay and dearness allowance of the salary in force on the day.</summary>
    public static decimal BasicAndDearness(Employee employee, IndiaPayrollSetup setup, DateTime day) =>
        employee.India?.SalaryOn(day) is { } salary
            ? salary.Components.Where(c => (setup.Component(c.ComponentId)?.CodeWages ?? DefaultTreatment(c.ComponentId)) is IndiaCodeWagesTreatment.Basic or IndiaCodeWagesTreatment.DearnessAllowance).Sum(c => c.Amount)
            : employee.GrossPerPeriod();

    /// <summary>The part of pay for leave not taken free of income tax: the least of the leave at average salary, capped at so many days a year of service, a number of months' average salary, the limit and the amount.</summary>
    public static decimal LeaveTaxFree(Employee employee, IndiaPayrollSetup setup, IndiaPayrollRateTable rates, DateTime lastDay, decimal leaveDays, decimal leavePay)
    {
        if (leavePay <= 0m || leaveDays <= 0m)
            return 0m;
        IndiaLeavingRules rules = rates.Leaving;
        decimal average = AverageSalary(employee, setup, lastDay, rules.LeaveTaxFreeMonths);
        int completed = employee.StartDate is { } joined ? ServiceBetween(joined, lastDay).Years : 0;
        decimal days = Math.Min(leaveDays, rules.LeaveTaxFreeDaysPerYear * completed);
        decimal byLeave = IndiaWages.Rupees(days * average / 30m);
        decimal byMonths = rules.LeaveTaxFreeMonths * average;
        decimal limit = rules.LeaveTaxFreeLimit > 0m ? rules.LeaveTaxFreeLimit : leavePay;
        return Math.Max(0m, Math.Min(Math.Min(leavePay, limit), Math.Min(byLeave, byMonths)));
    }

    /// <summary>The retrenchment compensation for someone retrenched on the day: days of average pay for each year of service.</summary>
    public static IndiaRetrenchmentQuote Retrenchment(CompanyData data, Employee employee, IndiaPayrollRateTable rates, DateTime lastDay)
    {
        IndiaLeavingRules rules = rates.Leaving;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        IndiaServiceLength service = employee.StartDate is { } joined ? ServiceBetween(joined, lastDay) : new IndiaServiceLength(0, 0, 0);
        int years = GratuityYears(service);
        int months = Math.Max(1, rules.RetrenchmentAverageMonths);
        DateTime first = new DateTime(lastDay.Year, lastDay.Month, 1).AddMonths(-months);
        decimal average = Enumerable.Range(0, months).Sum(i => MonthlyCodeWages(employee, setup, rates, first.AddMonths(i + 1).AddDays(-1))) / months;
        if (service.Years < rules.RetrenchmentMinimumYears || years == 0 || rules.RetrenchmentDaysPerMonth <= 0m)
            return new IndiaRetrenchmentQuote(service, years, average, 0m);
        return new IndiaRetrenchmentQuote(service, years, average, IndiaWages.Rupees(average * rules.RetrenchmentDaysPerYear / rules.RetrenchmentDaysPerMonth * years));
    }

    /// <summary>The part of retrenchment compensation free of income tax: all of it that the Code's own formula gives, up to the notified limit.</summary>
    public static decimal RetrenchmentTaxFree(IndiaLeavingRules rules, decimal compensation) =>
        Math.Max(0m, rules.RetrenchmentTaxFreeLimit > 0m ? Math.Min(compensation, rules.RetrenchmentTaxFreeLimit) : compensation);

    private static IndiaCodeWagesTreatment DefaultTreatment(string componentId) =>
        IndiaSalaryComponent.Defaults().FirstOrDefault(c => string.Equals(c.Id, componentId, StringComparison.OrdinalIgnoreCase))?.CodeWages
        ?? IndiaCodeWagesTreatment.Basic;
}
