using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The income tax to take from the month's salary: the year's tax on the whole year's expected salary, spread over the months left, as section 392 asks.</summary>
public static class IndiaSalaryTds
{
    public const string LineName = "Income tax (TDS)";

    public const string AgencyName = "Income Tax Department";

    /// <summary>The month's TDS line, and the year's working kept on the line so its payslip shows the year's tax.</summary>
    /// <param name="otherStatutory">The month's PF, ESI, Professional Tax and welfare fund lines, which the old regime deducts from taxable salary.</param>
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, decimal grossPay, IReadOnlyList<IndiaStatutoryLine> otherStatutory)
    {
        if (input.Employee.India == null)
            return [];

        IndiaTaxWorking working = Work(input, grossPay, otherStatutory);
        if (input.Line.India is { } india)
            india.IncomeTax = working;

        if (working.ThisMonth == 0m)
            return [];

        return
        [
            new IndiaStatutoryLine
            {
                Code = IndiaStatutoryCodes.Tds,
                Name = LineName,
                AgencyId = IndiaStatutoryCodes.IncomeTax,
                AgencyName = AgencyName,
                Employee = working.ThisMonth,
                Wages = grossPay,
            },
        ];
    }

    /// <summary>The year's tax and this month's share of it, under the employee's regime or the one given.</summary>
    public static IndiaTaxWorking Work(IndiaPayInput input, decimal grossPay, IReadOnlyList<IndiaStatutoryLine> otherStatutory, IndiaTaxRegime? regime = null)
    {
        decimal oneOff = Math.Clamp(input.Line.NonPeriodicPay, 0m, Math.Max(0m, grossPay));
        var thisMonth = new Month(grossPay, oneOff, EmployeeAmount(otherStatutory, IsProvidentFund), EmployeeAmount(otherStatutory, IsProfessionalTax));
        List<DateTime> ahead = MonthsAhead(input.Employee, input.PayDate, AddMonth(input.PayDate));
        return Work(input.Employee, input.Rates, input.PayDate, input.EarlierThisTaxYear, thisMonth, ahead,
            date => input with { Line = IndiaPayrollService.NewLine(input.Employee), PayDate = date, PeriodStart = FirstOf(date), PeriodEnd = LastOf(date) },
            regime ?? input.Employee.India?.TaxRegime ?? IndiaTaxRegime.New);
    }

    /// <summary>The year's tax between pay runs, for the employee window: what recorded pay runs took and what each month to come would take.</summary>
    public static IndiaTaxWorking Estimate(CompanyData data, Employee employee, IndiaPayrollRateTable rates, DateTime asOf, IndiaTaxRegime? regime = null)
    {
        DateTime yearStart = IndiaTaxYear.Start(asOf);
        var runs = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date >= yearStart && r.PayDate.Date <= asOf.Date)
            .Where(r => r.Lines.Any(l => l.EmployeeId == employee.Id))
            .OrderBy(r => r.PayDate)
            .ToList();
        List<PayRunLine> earlier = runs.SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id)).ToList();

        DateTime? lastPaid = runs.Count > 0 ? runs[^1].PayDate : null;
        string label = IndiaTaxYear.Label(asOf);
        foreach (IndiaEarlierMonth month in employee.India?.TaxYear(label)?.PaidBeforeArgo ?? [])
        {
            if (lastPaid == null || month.Month > lastPaid)
                lastPaid = month.Month;
        }

        DateTime from = lastPaid is { } paid ? AddMonth(paid) : Later(yearStart, employee.StartDate);
        List<DateTime> ahead = MonthsAhead(employee, asOf, from);
        return Work(employee, rates, asOf, earlier, null, ahead,
            date => new IndiaPayInput(employee, IndiaPayrollService.NewLine(employee), date, FirstOf(date), LastOf(date), rates, earlier),
            regime ?? employee.India?.TaxRegime ?? IndiaTaxRegime.New);
    }

    /// <summary>This month's pay: gross, the one-off part of it such as a bonus, and the PF and Professional Tax taken.</summary>
    private sealed record Month(decimal Gross, decimal OneOff, decimal ProvidentFund, decimal ProfessionalTax);

    private static IndiaTaxWorking Work(Employee employee, IndiaPayrollRateTable table, DateTime payDate, IReadOnlyList<PayRunLine> earlier,
        Month? thisMonth, List<DateTime> ahead, Func<DateTime, IndiaPayInput> monthAhead, IndiaTaxRegime regime)
    {
        IndiaIncomeTaxRates rates = table.IncomeTax;
        if (rates.NewRegime.Slabs.Count == 0 || rates.OldRegime.Slabs.Count == 0)
            throw new IndiaPayrollNotSupportedException("The payroll tables have no income tax figures.");

        IndiaEmployee india = employee.India ?? new IndiaEmployee();
        DateTime yearStart = IndiaTaxYear.Start(payDate);
        DateTime yearEnd = IndiaTaxYear.End(payDate);
        string label = IndiaTaxYear.Label(payDate);
        IndiaTaxYearDetails? details = india.TaxYear(label);
        IndiaEarlierEmployers others = details?.EarlierEmployers ?? new IndiaEarlierEmployers();
        List<IndiaEarlierMonth> before = details?.PaidBeforeArgo.Where(m => m.Month.Date >= yearStart && m.Month.Date <= yearEnd).ToList() ?? [];

        decimal regularThisMonth = thisMonth == null ? 0m : thisMonth.Gross - thisMonth.OneOff;
        decimal monthly = employee.GrossPerPeriod() > 0m ? employee.GrossPerPeriod() : regularThisMonth;
        decimal aheadPf = 0m;
        decimal aheadPt = 0m;
        foreach (DateTime date in ahead)
        {
            IndiaPayInput month = monthAhead(date);
            var statutory = IndiaSocialSecurity.Calculate(month, monthly).Concat(IndiaStateLevies.Calculate(month, monthly)).ToList();
            aheadPf += EmployeeAmount(statutory, IsProvidentFund);
            aheadPt += EmployeeAmount(statutory, IsProfessionalTax);
        }

        var year = new IndiaSalaryYear
        {
            Salary = earlier.Sum(l => l.GrossPay) + before.Sum(m => m.Gross) + others.Salary + regularThisMonth + monthly * ahead.Count,
            // A pay run line holds one gross amount with no split into its parts, so no house rent allowance is known to exempt.
            HouseRentAllowance = 0m,
            BasicPay = 0m,
            MonthsEmployed = MonthsEmployed(employee, yearStart, yearEnd),
            ProvidentFund = EarlierAmount(earlier, IsProvidentFund) + before.Sum(m => m.ProvidentFund) + others.ProvidentFund
                            + (thisMonth?.ProvidentFund ?? 0m) + aheadPf,
            ProfessionalTax = EarlierAmount(earlier, IsProfessionalTax) + before.Sum(m => m.ProfessionalTax) + others.ProfessionalTax
                              + (thisMonth?.ProfessionalTax ?? 0m) + aheadPt,
            OtherIncome = others.OtherIncome,
        };
        decimal takenBefore = EarlierAmount(earlier, IsTds) + before.Sum(m => m.Tds) + others.Tds;

        int age = IndiaIncomeTax.AgeAtEndOf(yearEnd, india.DateOfBirth);
        bool proofsNeeded = ProofsNeeded(payDate, yearStart, rates);
        IndiaTaxWorking regular = IndiaSalaryTaxYear.Work(year, regime, age, employee.Address.City, details?.Declarations, proofsNeeded, rates);
        decimal oneOff = thisMonth?.OneOff ?? 0m;
        IndiaTaxWorking working = oneOff == 0m
            ? regular
            : IndiaSalaryTaxYear.Work(year with { Salary = year.Salary + oneOff }, regime, age, employee.Address.City, details?.Declarations, proofsNeeded, rates);

        // A bonus is taxed in full in the month it is paid, so the months after it don't take more for it.
        decimal share = ahead.Count == 0 ? regular.TaxForYear - takenBefore : Rupees((regular.TaxForYear - takenBefore) / (ahead.Count + 1));
        decimal thisMonthTds = thisMonth == null ? 0m : Math.Max(0m, share + working.TaxForYear - regular.TaxForYear);

        bool noPan = !IndianIds.IsPan(india.Pan) && working.TaxForYear > 0m;
        decimal noPanMinimum = Rupees(monthly * rates.NoPanRate);
        if (noPan && thisMonth != null)
            thisMonthTds = Math.Max(thisMonthTds, Rupees(thisMonth.Gross * rates.NoPanRate));

        working.TaxYear = label;
        working.TakenBefore = takenBefore;
        working.ThisMonth = thisMonthTds;
        working.MonthsAfter = ahead.Count;
        decimal eachAfter = ahead.Count == 0 ? 0m : Math.Max(0m, Rupees((working.TaxForYear - takenBefore - thisMonthTds) / ahead.Count));
        working.EachMonthAfter = noPan && ahead.Count > 0 ? Math.Max(eachAfter, noPanMinimum) : eachAfter;
        working.NoPan = noPan;
        if (noPan)
            working.Unchecked = [.. working.Unchecked.Union(IndiaSalaryTaxYear.Unchecked(rates, [IndiaIncomeTaxFigures.NoPan]))];

        return working;
    }

    /// <summary>The months after the given one, up to the end of the tax year or the employee's last day, each on the same day of the month as the pay date where it has one.</summary>
    private static List<DateTime> MonthsAhead(Employee employee, DateTime payDate, DateTime from)
    {
        DateTime yearEnd = IndiaTaxYear.End(payDate);
        DateTime last = employee.EndDate is { } end && end.Date < yearEnd ? end.Date : yearEnd;
        var months = new List<DateTime>();
        for (DateTime month = FirstOf(from); month <= last; month = month.AddMonths(1))
        {
            months.Add(new DateTime(month.Year, month.Month, Math.Min(payDate.Day, DateTime.DaysInMonth(month.Year, month.Month))));
        }

        return months;
    }

    private static int MonthsEmployed(Employee employee, DateTime yearStart, DateTime yearEnd)
    {
        DateTime first = FirstOf(Later(yearStart, employee.StartDate));
        DateTime last = employee.EndDate is { } end && end.Date < yearEnd ? end.Date : yearEnd;
        return last < first ? 0 : (last.Year - first.Year) * 12 + last.Month - first.Month + 1;
    }

    private static bool ProofsNeeded(DateTime payDate, DateTime yearStart, IndiaIncomeTaxRates rates)
    {
        int month = rates.ProofsNeededFromMonth;
        if (month is < 1 or > 12)
            return false;

        return payDate.Date >= new DateTime(month >= 4 ? yearStart.Year : yearStart.Year + 1, month, 1);
    }

    private static bool IsProvidentFund(string code) => code == IndiaStatutoryCodes.ProvidentFund;

    private static bool IsProfessionalTax(string code) => code.StartsWith(IndiaStatutoryCodes.ProfessionalTaxPrefix, StringComparison.Ordinal);

    private static bool IsTds(string code) => code == IndiaStatutoryCodes.Tds;

    private static decimal EmployeeAmount(IEnumerable<IndiaStatutoryLine> lines, Func<string, bool> code) =>
        lines.Where(s => code(s.Code)).Sum(s => s.Employee);

    private static decimal EarlierAmount(IEnumerable<PayRunLine> lines, Func<string, bool> code) =>
        lines.Sum(l => EmployeeAmount(l.India?.Statutory ?? [], code));

    private static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    private static DateTime Later(DateTime date, DateTime? other) => other is { } o && o.Date > date ? o.Date : date;

    private static DateTime FirstOf(DateTime date) => new(date.Year, date.Month, 1);

    private static DateTime LastOf(DateTime date) => FirstOf(date).AddMonths(1).AddDays(-1);

    private static DateTime AddMonth(DateTime date) => FirstOf(date).AddMonths(1);
}
