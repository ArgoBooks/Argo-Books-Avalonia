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
    public static IReadOnlyList<IndiaStatutoryLine> Calculate(IndiaPayInput input, IndiaWageBreakdown wages, IReadOnlyList<IndiaStatutoryLine> otherStatutory)
    {
        if (input.Employee.India == null)
            return [];

        IndiaTaxWorking working = Work(input, wages, otherStatutory);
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
                Wages = wages.Gross,
            },
        ];
    }

    /// <summary>The year's tax and this month's share of it, under the employee's regime or the one given.</summary>
    public static IndiaTaxWorking Work(IndiaPayInput input, IndiaWageBreakdown wages, IReadOnlyList<IndiaStatutoryLine> otherStatutory, IndiaTaxRegime? regime = null)
    {
        var thisMonth = new Month(Pay.Of(wages.Earnings), EmployeeAmount(otherStatutory, IsProvidentFund), EmployeeAmount(otherStatutory, IsProfessionalTax),
            AsRecorded(input.Employee, wages, otherStatutory));
        List<DateTime> ahead = MonthsAhead(input.Employee, input.PayDate, AddMonth(input.PayDate));
        return Work(input, thisMonth, ahead, regime ?? input.Employee.India?.TaxRegime ?? IndiaTaxRegime.New);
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
        var basis = new IndiaPayInput(employee, IndiaPayrollService.NewLine(employee), asOf, FirstOf(asOf), LastOf(asOf), rates, earlier)
        {
            Setup = data.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup(),
        };
        return Work(basis, null, ahead, regime ?? employee.India?.TaxRegime ?? IndiaTaxRegime.New);
    }

    /// <summary>Taxable pay split the way the year's tax needs it; components the setup marks exempt are left out.</summary>
    /// <param name="Regular">Monthly salary, which the months to come are expected to repeat.</param>
    /// <param name="OneOff">Overtime and one-off pay such as a bonus, taxed in full in the month paid.</param>
    /// <param name="BasicPay">Basic pay, dearness allowance and retaining allowance, which rule 279 measures house rent allowance against.</param>
    private sealed record Pay(decimal Regular, decimal OneOff, decimal HouseRentAllowance, decimal BasicPay)
    {
        public static readonly Pay None = new(0m, 0m, 0m, 0m);

        public decimal Taxable => Regular + OneOff;

        public static Pay Of(IEnumerable<IndiaEarning> earnings)
        {
            decimal regular = 0m, oneOff = 0m, hra = 0m, basic = 0m;
            foreach (IndiaEarning earning in earnings.Where(e => e.Taxable != IndiaTaxTreatment.Exempt))
            {
                if (earning.PaidAs == IndiaComponentPaidAs.Monthly)
                    regular += earning.Amount - earning.TaxExempt;
                else
                    oneOff += earning.Amount - earning.TaxExempt;
                if (earning.Taxable == IndiaTaxTreatment.HraOldRegime)
                    hra += earning.Amount;
                if (earning.CodeWages.IsBasicPay())
                    basic += earning.Amount;
            }

            return new Pay(regular, oneOff, hra, basic);
        }

        /// <summary>A recorded line's pay; a line kept without its components counts its gross as taxable salary.</summary>
        public static Pay Of(PayRunLine line) =>
            line.India?.Earnings is { Count: > 0 } earnings ? Of(earnings) : new Pay(line.GrossPay, 0m, 0m, 0m);

        public static Pay operator +(Pay a, Pay b) =>
            new(a.Regular + b.Regular, a.OneOff + b.OneOff, a.HouseRentAllowance + b.HouseRentAllowance, a.BasicPay + b.BasicPay);
    }

    /// <summary>This month's taxable pay and the PF and Professional Tax taken from it.</summary>
    /// <param name="Line">The month as a recorded line, which the months to come count as an earlier month.</param>
    private sealed record Month(Pay Pay, decimal ProvidentFund, decimal ProfessionalTax, PayRunLine Line);

    // Each month to come sees the months before it as recorded, since a state's Professional Tax can take what earlier months left owing.
    private static PayRunLine AsRecorded(Employee employee, IndiaWageBreakdown wages, IEnumerable<IndiaStatutoryLine> statutory)
    {
        PayRunLine line = IndiaPayrollService.NewLine(employee);
        line.GrossPay = wages.Gross;
        line.India ??= new IndiaPayLine();
        line.India.WageMonth = wages.WageMonth;
        line.India.Earnings = [.. wages.Earnings];
        line.India.Statutory = [.. statutory];
        return line;
    }

    /// <param name="basis">The month being worked out, or for an estimate the date it is made on; each month to come is worked out like it.</param>
    private static IndiaTaxWorking Work(IndiaPayInput basis, Month? thisMonth, List<DateTime> ahead, IndiaTaxRegime regime)
    {
        Employee employee = basis.Employee;
        DateTime payDate = basis.PayDate;
        IReadOnlyList<PayRunLine> earlier = basis.EarlierThisTaxYear;
        IndiaIncomeTaxRates rates = basis.TdsRates.IncomeTax;
        if (rates.NewRegime.Slabs.Count == 0 || rates.OldRegime.Slabs.Count == 0)
            throw new IndiaPayrollNotSupportedException("The payroll tables have no income tax figures.");

        IndiaEmployee india = employee.India ?? new IndiaEmployee();
        DateTime yearStart = IndiaTaxYear.Start(payDate);
        DateTime yearEnd = IndiaTaxYear.End(payDate);
        string label = IndiaTaxYear.Label(payDate);
        IndiaTaxYearDetails? details = india.TaxYear(label);
        IndiaEarlierEmployers others = details?.EarlierEmployers ?? new IndiaEarlierEmployers();
        List<IndiaEarlierMonth> before = details?.PaidBeforeArgo.Where(m => m.Month.Date >= yearStart && m.Month.Date <= yearEnd).ToList() ?? [];

        Pay current = thisMonth?.Pay ?? Pay.None;
        Pay paid = earlier.Aggregate(Pay.None, (sum, line) => sum + Pay.Of(line))
                   + before.Aggregate(Pay.None, (sum, m) => sum + new Pay(m.Gross, 0m, m.HouseRentAllowance, m.BasicPay));
        Pay coming = Pay.None;
        decimal comingGross = 0m;
        decimal aheadPf = 0m;
        decimal aheadPt = 0m;
        List<PayRunLine> seen = thisMonth == null ? [.. earlier] : [.. earlier, thisMonth.Line];
        foreach (DateTime date in ahead)
        {
            PayRunLine line = IndiaPayrollService.NewLine(employee);
            // Someone paid without a salary, such as by the hour, is expected to earn in the months to come what they earn this month.
            if (line.BasePay == 0m && india.Salaries.Count == 0)
                line.BasePay = current.Regular;

            // A month to come is paid and earned in the pay date's year, so its levies go by that year's edition and months too.
            IndiaPayInput month = basis with
            {
                Line = line, PayDate = date, PeriodStart = FirstOf(date), PeriodEnd = LastOf(date), Rates = basis.TdsRates, PayDateRates = null,
                EarlierThisTaxYear = [.. seen], EarlierThisWageYear = null,
            };
            IndiaWageBreakdown wages = IndiaWages.For(month);
            var statutory = IndiaSocialSecurity.Calculate(month, wages).Concat(IndiaStateLevies.Calculate(month, wages.Gross, IndiaStateLevies.ContextFor(month, wages))).ToList();
            coming += Pay.Of(wages.Earnings);
            comingGross += wages.Gross;
            aheadPf += EmployeeAmount(statutory, IsProvidentFund);
            aheadPt += EmployeeAmount(statutory, IsProfessionalTax);
            seen.Add(AsRecorded(employee, wages, statutory));
        }

        Pay regularYear = paid + (current with { OneOff = 0m }) + coming;
        var year = new IndiaSalaryYear
        {
            Salary = regularYear.Taxable + others.Salary,
            HouseRentAllowance = regularYear.HouseRentAllowance,
            BasicPay = regularYear.BasicPay,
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
        IndiaTaxWorking working = current.OneOff == 0m
            ? regular
            : IndiaSalaryTaxYear.Work(year with { Salary = year.Salary + current.OneOff }, regime, age, employee.Address.City, details?.Declarations, proofsNeeded, rates);

        // A bonus is taxed in full in the month it is paid, so the months after it don't take more for it.
        decimal share = ahead.Count == 0 ? regular.TaxForYear - takenBefore : Rupees((regular.TaxForYear - takenBefore) / (ahead.Count + 1));
        decimal thisMonthTds = thisMonth == null ? 0m : Math.Max(0m, share + working.TaxForYear - regular.TaxForYear);

        bool noPan = !IndianIds.IsPan(india.Pan) && working.TaxForYear > 0m;
        if (noPan && thisMonth != null)
            thisMonthTds = Math.Max(thisMonthTds, Rupees(current.Taxable * rates.NoPanRate));

        working.TaxYear = label;
        working.TakenBefore = takenBefore;
        working.ThisMonth = thisMonthTds;
        working.MonthsAfter = ahead.Count;
        decimal eachAfter = ahead.Count == 0 ? 0m : Math.Max(0m, Rupees((working.TaxForYear - takenBefore - thisMonthTds) / ahead.Count));
        working.EachMonthAfter = noPan && ahead.Count > 0 ? Math.Max(eachAfter, Rupees(comingGross / ahead.Count * rates.NoPanRate)) : eachAfter;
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
