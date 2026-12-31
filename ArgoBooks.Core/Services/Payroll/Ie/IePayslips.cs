using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>One row of an Irish payslip, for this pay and the tax year to date; the name is English and is translated when printed.</summary>
public sealed record IePayslipAmount(string Name, decimal ThisPay, decimal YearToDate);

/// <summary>The insurable weeks at one PRSI subclass, such as A1 for 1 week.</summary>
public sealed record IePayslipPrsiWeeks(string Subclass, int Weeks);

/// <summary>Everything an Irish payslip prints, which section 4 of the Payment of Wages Act 1991 asks for, as figures and English names.</summary>
public sealed record IePayslipFigures
{
    public string EmployerName { get; init; } = string.Empty;

    /// <summary>The business's address on one line, such as "14 Dominick Street Lower, Galway H91 X2R4".</summary>
    public string EmployerAddress { get; init; } = string.Empty;

    /// <summary>The employer registration number Revenue knows the business by.</summary>
    public string EmployerNumber { get; init; } = string.Empty;

    public string EmployeeName { get; init; } = string.Empty;

    public string JobTitle { get; init; } = string.Empty;

    /// <summary>The PPSN in full, which the payslip carries; empty when the employee has none.</summary>
    public string Ppsn { get; init; } = string.Empty;

    public string EmploymentId { get; init; } = string.Empty;

    public DateTime PayDate { get; init; }

    public PayFrequency Frequency { get; init; }

    public int TaxYear { get; init; }

    public int PeriodNumber { get; init; }

    /// <summary>2 and up for a later run in the same period, such as a bonus paid on its own.</summary>
    public int RunSequence { get; init; } = 1;

    public IePaymentMethod PaymentMethod { get; init; }

    /// <summary>The IBAN with only its country, check digits and last four shown; empty when there is none.</summary>
    public string MaskedIban { get; init; } = string.Empty;

    /// <summary>The pay that is paid out, item by item.</summary>
    public IReadOnlyList<IePayslipAmount> Pay { get; init; } = [];

    /// <summary>Benefits in kind at their notional value, which are inside gross pay but never paid out.</summary>
    public IReadOnlyList<IePayslipAmount> Benefits { get; init; } = [];

    /// <summary>Cash pay and benefits together, as Revenue counts gross pay.</summary>
    public IePayslipAmount Gross { get; init; } = new(IePayslips.GrossPay, 0m, 0m);

    /// <summary>Allowances paid with the wages tax free, such as remote working, which are outside gross pay but in net pay.</summary>
    public IReadOnlyList<IePayslipAmount> TaxFree { get; init; } = [];

    /// <summary>Every deduction, statutory ones first; a refund is a negative amount.</summary>
    public IReadOnlyList<IePayslipAmount> Deductions { get; init; } = [];

    public IePayslipAmount Total => new(IePayslips.TotalDeductions, Deductions.Sum(d => d.ThisPay), Deductions.Sum(d => d.YearToDate));

    public decimal NetPay { get; init; }

    /// <summary>The tax, USC and PRSI on benefits this pay couldn't cover, which later pay takes back.</summary>
    public decimal OwedCarried { get; init; }

    /// <summary>The RPN the pay was worked out with; null under emergency tax.</summary>
    public string? RpnNumber { get; init; }

    public IeTaxBasis Basis { get; init; }

    public IeEmergencyReason? EmergencyReason { get; init; }

    public IeUscStatus UscStatus { get; init; }

    /// <summary>The USC rate under emergency tax, in percent.</summary>
    public decimal EmergencyUscPercent { get; init; }

    public IePrsiClass PrsiClass { get; init; }

    public bool PrsiExempt { get; init; }

    public IReadOnlyList<IePayslipPrsiWeeks> PrsiWeeks { get; init; } = [];

    public decimal PeriodCredits { get; init; }

    public decimal PeriodCutOff { get; init; }

    public decimal CumulativeCredits { get; init; }

    public decimal CumulativeCutOff { get; init; }

    /// <summary>What the employer paid on top: PRSI, MyFutureFund and pensions, each when it isn't zero.</summary>
    public IReadOnlyList<IePayslipAmount> EmployerPaid { get; init; } = [];

    public string RateEdition { get; init; } = string.Empty;
}

/// <summary>Puts an Irish payslip together from a pay run line's stored figures and this employment's other pay in the tax year, so a reprint matches what the employee was given.</summary>
public static class IePayslips
{
    public const string GrossPay = "Gross pay";
    public const string TotalDeductions = "Total deductions";
    public const string IncomeTax = "Income tax (PAYE)";
    public const string Usc = "Universal Social Charge";
    public const string Prsi = "PRSI";
    public const string Lpt = "Local Property Tax";
    public const string MyFutureFund = "MyFutureFund";
    public const string OwedFromEarlier = "Owed from earlier pay";

    public static IePayslipFigures For(CompanyData data, PayRun run, PayRunLine line)
    {
        Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
        IeEmployee ie = employee?.Ie ?? new IeEmployee();
        IePayLine pay = line.Ie ?? new IePayLine();
        List<IePayLine> year = [.. EarlierThisYear(data, run, line).Select(l => l.Ie!), pay];
        bool emergency = pay.Basis == IeTaxBasis.Emergency;

        return new IePayslipFigures
        {
            EmployerName = data.Settings.Company.Name,
            EmployerAddress = AddressLine(data.Settings.Company),
            EmployerNumber = data.Settings.Company.IePayroll?.EmployerRegistrationNumber.Trim() ?? string.Empty,
            EmployeeName = line.EmployeeName.Length > 0 ? line.EmployeeName : employee?.Name ?? string.Empty,
            JobTitle = ie.JobTitle.Trim(),
            Ppsn = IeIds.Normalize(ie.Ppsn.Length > 0 ? ie.Ppsn : pay.Reported?.Ppsn),
            EmploymentId = (ie.EmploymentId.Length > 0 ? ie.EmploymentId : pay.Reported?.EmploymentId ?? string.Empty).Trim(),
            PayDate = run.PayDate,
            Frequency = pay.Frequency,
            TaxYear = pay.TaxYear > 0 ? pay.TaxYear : run.PayDate.Year,
            PeriodNumber = pay.PeriodNumber,
            RunSequence = Math.Max(1, pay.RunSequence),
            PaymentMethod = ie.PaymentMethod,
            MaskedIban = ie.PaymentMethod == IePaymentMethod.BankTransfer ? IeIds.MaskIban(ie.Iban) : string.Empty,
            Pay = Items(year, pay, i => !i.IsNotional && !IePay.IsTaxFree(i)),
            Benefits = Items(year, pay, i => i.IsNotional),
            Gross = new IePayslipAmount(GrossPay, pay.GrossPay, year.Sum(l => l.GrossPay)),
            TaxFree = Items(year, pay, IePay.IsTaxFree),
            Deductions = Deductions(year, pay),
            NetPay = line.Ie != null ? pay.NetPay : line.NetPay,
            OwedCarried = pay.OwedByEmployee,
            RpnNumber = emergency ? null : pay.Rpn?.RpnNumber,
            Basis = pay.Basis,
            EmergencyReason = emergency ? pay.EmergencyReason : null,
            UscStatus = pay.Usc.Status,
            EmergencyUscPercent = emergency ? pay.Usc.Bands.FirstOrDefault()?.Rate ?? 0m : 0m,
            PrsiClass = pay.Prsi.Class,
            PrsiExempt = pay.Prsi.Exempt,
            PrsiWeeks = [.. pay.Prsi.Weeks.Select(w => new IePayslipPrsiWeeks(w.Subclass, w.Weeks))],
            PeriodCredits = pay.Tax.PeriodCredits,
            PeriodCutOff = pay.Tax.PeriodCutOff,
            CumulativeCredits = pay.Tax.CumulativeCredits,
            CumulativeCutOff = pay.Tax.CumulativeCutOff,
            EmployerPaid = EmployerPaid(year, pay),
            RateEdition = run.RateEditionId,
        };
    }

    /// <summary>The employee's lines from approved runs that stand, in the line's tax year and this employment, paid before this one; voided runs and drafts are left out.</summary>
    public static IReadOnlyList<PayRunLine> EarlierThisYear(CompanyData data, PayRun run, PayRunLine line)
    {
        int taxYear = line.Ie is { TaxYear: > 0 } ie ? ie.TaxYear : run.PayDate.Year;
        int sequence = line.Ie?.RunSequence ?? 1;
        DateTime order = run.ApprovedAt ?? run.CreatedAt;
        // A rehire is a new employment, so pay before the latest start date belongs to the old one; a start after this pay means the line is from the old one.
        DateTime? started = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId)?.StartDate?.Date;
        if (started > run.PayDate.Date)
            started = null;

        return
        [
            .. data.PayRuns
                .Where(r => r.Id != run.Id && IePayrollService.Stands(r) && r.PayDate.Date <= run.PayDate.Date && (started == null || r.PayDate.Date >= started.Value))
                .SelectMany(r => r.Lines.Where(l => l.EmployeeId == line.EmployeeId && l.Ie?.TaxYear == taxYear).Select(l => (Run: r, Line: l)))
                .Where(x => x.Run.PayDate.Date < run.PayDate.Date || PaidBefore(x.Line.Ie!.RunSequence, x.Run.ApprovedAt ?? x.Run.CreatedAt, sequence, order))
                .OrderBy(x => x.Run.PayDate)
                .ThenBy(x => x.Line.Ie!.RunSequence)
                .Select(x => x.Line),
        ];
    }

    /// <summary>The business's address on one line, such as "14 Dominick Street Lower, Galway H91 X2R4".</summary>
    public static string AddressLine(CompanyInfo company) =>
        string.Join(", ", new[]
        {
            company.Address?.Trim(),
            string.Join(" ", new[] { company.City?.Trim(), company.PostalCode?.Trim() }.Where(p => !string.IsNullOrEmpty(p))),
        }.Where(p => !string.IsNullOrEmpty(p)));

    // Two runs on one pay date go in their run order, and the one approved first stands first when they share it.
    private static bool PaidBefore(int otherSequence, DateTime otherOrder, int sequence, DateTime order) =>
        otherSequence != sequence ? otherSequence < sequence : otherOrder < order;

    /// <summary>The items the filter picks, one row per name with this pay's amount and the year's, in the order they were first paid.</summary>
    private static List<IePayslipAmount> Items(List<IePayLine> year, IePayLine pay, Func<IePayItemLine, bool> pick)
    {
        List<(IePayItemLine Item, bool ThisPay)> all = [.. year.SelectMany(l => l.Items.Where(pick).Select(i => (i, ReferenceEquals(l, pay))))];
        return
        [
            .. all.GroupBy(x => x.Item.Name.Trim(), StringComparer.Ordinal)
                .OrderBy(g => g.Min(x => (int)x.Item.Kind))
                .Select(g => new IePayslipAmount(g.Key, g.Where(x => x.ThisPay).Sum(x => x.Item.Amount), g.Sum(x => x.Item.Amount)))
                .Where(a => a.ThisPay != 0m || a.YearToDate != 0m),
        ];
    }

    private static List<IePayslipAmount> Deductions(List<IePayLine> year, IePayLine pay)
    {
        // Income tax, USC and PRSI always show, so a pay with none of them says so rather than leaving the reader to wonder.
        var rows = new List<IePayslipAmount>
        {
            new(IncomeTax, pay.Tax.Tax, year.Sum(l => l.Tax.Tax)),
            new(Usc, pay.Usc.Usc, year.Sum(l => l.Usc.Usc)),
            new(Prsi, pay.Prsi.Employee, year.Sum(l => l.Prsi.Employee)),
        };
        AddIfAny(rows, new IePayslipAmount(Lpt, pay.Lpt, year.Sum(l => l.Lpt)));
        rows.AddRange(Pensions(year, pay, p => p.Employee));
        AddIfAny(rows, new IePayslipAmount(MyFutureFund, pay.MyFutureFund?.Employee ?? 0m, year.Sum(l => l.MyFutureFund?.Employee ?? 0m)));

        List<(IeDeductionLine Item, bool ThisPay)> others = [.. year.SelectMany(l => l.Deductions.Select(d => (d, ReferenceEquals(l, pay))))];
        rows.AddRange(others
            .GroupBy(x => x.Item.Name.Trim(), StringComparer.Ordinal)
            .OrderBy(g => g.Min(x => (int)x.Item.Kind))
            .Select(g => new IePayslipAmount(g.Key, g.Where(x => x.ThisPay).Sum(x => x.Item.Amount), g.Sum(x => x.Item.Amount)))
            .Where(a => a.ThisPay != 0m || a.YearToDate != 0m));
        AddIfAny(rows, new IePayslipAmount(OwedFromEarlier, pay.Recovered, year.Sum(l => l.Recovered)));
        return rows;
    }

    private static List<IePayslipAmount> EmployerPaid(List<IePayLine> year, IePayLine pay)
    {
        var rows = new List<IePayslipAmount>();
        AddIfPaid(rows, new IePayslipAmount(Prsi, pay.Prsi.Employer, year.Sum(l => l.Prsi.Employer)));
        AddIfPaid(rows, new IePayslipAmount(MyFutureFund, pay.MyFutureFund?.Employer ?? 0m, year.Sum(l => l.MyFutureFund?.Employer ?? 0m)));
        rows.AddRange(Pensions(year, pay, p => p.Employer).Where(p => p.ThisPay != 0m));
        return rows;
    }

    /// <summary>One row per pension, named by its kind, with the provider added only when two pensions share a kind.</summary>
    private static IEnumerable<IePayslipAmount> Pensions(List<IePayLine> year, IePayLine pay, Func<IePensionLine, decimal> amount)
    {
        List<(IePensionLine Line, bool ThisPay)> all = [.. year.SelectMany(l => l.Pensions.Select(p => (p, ReferenceEquals(l, pay))))];
        List<IGrouping<string, (IePensionLine Line, bool ThisPay)>> byPension = [.. all.GroupBy(x => x.Line.PensionId, StringComparer.Ordinal)];
        HashSet<IePensionType> shared = [.. byPension.GroupBy(g => g.Last().Line.Type).Where(t => t.Count() > 1).Select(t => t.Key)];
        return byPension
            .Select(g =>
            {
                IePensionLine latest = g.Last().Line;
                string name = IePayrollEngine.PensionName(latest.Type);
                if (shared.Contains(latest.Type) && latest.Provider.Trim().Length > 0)
                    name = $"{name} ({latest.Provider.Trim()})";
                return new IePayslipAmount(name, g.Where(x => x.ThisPay).Sum(x => amount(x.Line)), g.Sum(x => amount(x.Line)));
            })
            .Where(a => a.ThisPay != 0m || a.YearToDate != 0m);
    }

    private static void AddIfAny(List<IePayslipAmount> rows, IePayslipAmount row)
    {
        if (row.ThisPay != 0m || row.YearToDate != 0m)
            rows.Add(row);
    }

    private static void AddIfPaid(List<IePayslipAmount> rows, IePayslipAmount row)
    {
        if (row.ThisPay != 0m)
            rows.Add(row);
    }
}
