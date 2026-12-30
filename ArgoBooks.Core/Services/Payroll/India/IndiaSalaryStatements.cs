using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>One employee's salary and tax for the tax year, the figures Form No. 130 Part C (Annexure-I) sets out.</summary>
/// <param name="Working">The year's tax, worked out the way the pay runs work it.</param>
/// <param name="Final">True once a pay run for March is recorded, so no month of the year is an estimate.</param>
/// <param name="ExemptPay">Pay from components the setup marks exempt, which the form reports and then takes out under section 11.</param>
/// <param name="TdsByQuarter">The tax this employer took in each quarter, April–June first.</param>
/// <param name="GratuityTaxFree">The part of a final settlement's gratuity free of tax, which section 19(1) takes off salary.</param>
/// <param name="LeaveTaxFree">The part of a final settlement's pay for leave not taken free of tax, which section 19(1) takes off salary.</param>
/// <param name="RetrenchmentTaxFree">The part of a final settlement's retrenchment compensation free of tax, which section 19(1) takes off salary.</param>
public sealed record IndiaSalaryStatement(
    Employee Employee, int TaxYear, DateTime From, DateTime To, IndiaTaxWorking Working, bool Final,
    decimal EarlierSalary, decimal EarlierTds, decimal ExemptPay,
    IReadOnlyList<(string Name, decimal Amount)> Components, IReadOnlyList<decimal> PaidByQuarter, IReadOnlyList<decimal> TdsByQuarter,
    decimal GratuityTaxFree = 0m, decimal LeaveTaxFree = 0m, decimal RetrenchmentTaxFree = 0m)
{
    /// <summary>Line 1(a): this employer's salary, exempt components and the tax-free parts of a settlement included.</summary>
    public decimal Salary => Math.Max(0m, Working.Salary - EarlierSalary) + ExemptPay + GratuityTaxFree + LeaveTaxFree + RetrenchmentTaxFree;

    /// <summary>Line 2(f): the house rent allowance and components exempt under section 11.</summary>
    public decimal Exemptions => Working.HraExempt + ExemptPay;

    /// <summary>Line 5: Professional Tax, the standard deduction and the tax-free parts of a settlement.</summary>
    public decimal Deductions => Working.ProfessionalTax + Working.StandardDeduction + GratuityTaxFree + LeaveTaxFree + RetrenchmentTaxFree;

    /// <summary>Line 6: income under the head "Salaries".</summary>
    public decimal SalaryIncome => Math.Max(0m, Salary - Exemptions + EarlierSalary - Deductions);

    /// <summary>Line 9: gross total income.</summary>
    public decimal GrossTotalIncome => Math.Max(0m, SalaryIncome + Working.OtherIncome - Working.HomeLoanInterest);

    /// <summary>Line 11: the Chapter VIII deductions.</summary>
    public decimal ChapterDeductions => Working.Savings + Working.OwnPension + Working.HealthInsurance;

    /// <summary>Line 21: tax left after what other employers took.</summary>
    public decimal NetTaxPayable => Working.TaxForYear - EarlierTds;
}

/// <summary>The yearly salary and tax statements the employer gives each employee: Part C of Form No. 130, which Parts A and B from TRACES join.</summary>
public static class IndiaSalaryStatements
{
    /// <summary>Rule 215 gives the statement until 15 June after the tax year.</summary>
    public static DateTime Due(int taxYear) => new(taxYear + 1, 6, 15);

    /// <summary>Whether a pay run for March of the tax year is recorded, after which the statements are final.</summary>
    public static bool MarchPaid(CompanyData data, int taxYear)
    {
        var march = new DateTime(taxYear + 1, 3, 1);
        return data.PayRuns.Any(r => r.Status == PayRunStatus.Approved && r.VoidsPayRunId == null
                                     && r.PeriodEnd.Date >= march && r.PeriodEnd.Date <= march.AddMonths(1).AddDays(-1)
                                     && r.Lines.Any(l => l.India != null));
    }

    /// <summary>A statement for each employee paid in the tax year, by name.</summary>
    public static IReadOnlyList<IndiaSalaryStatement> For(CompanyData data, IndiaPayrollRateTable rates, int taxYear)
    {
        DateTime start = new(taxYear, 4, 1);
        DateTime end = start.AddYears(1).AddDays(-1);
        HashSet<string> paid = IndiaSalaryTdsReturns.LinesIn(data, start, end).Select(p => p.Line.EmployeeId).ToHashSet(StringComparer.Ordinal);
        bool final = MarchPaid(data, taxYear);
        return data.Employees
            .Where(e => e.India != null && paid.Contains(e.Id))
            .OrderBy(e => e.Name, StringComparer.CurrentCulture)
            .Select(e => Statement(data, e, rates, taxYear, final))
            .ToList();
    }

    public static IndiaSalaryStatement Statement(CompanyData data, Employee employee, IndiaPayrollRateTable rates, int taxYear, bool final)
    {
        DateTime start = new(taxYear, 4, 1);
        DateTime end = start.AddYears(1).AddDays(-1);
        IndiaTaxWorking working = IndiaSalaryTds.Estimate(data, employee, rates, end);
        IndiaTaxYearDetails? details = employee.India?.TaxYear(IndiaTaxYear.Label(start));
        List<PayRunLine> lines = IndiaSalaryTdsReturns.LinesIn(data, start, end)
            .Where(p => p.Line.EmployeeId == employee.Id)
            .Select(p => p.Line)
            .ToList();
        List<(DateTime Month, decimal Gross, decimal Tds)> months = IndiaSalaryTdsReturns.LinesIn(data, start, end)
            .Where(p => p.Line.EmployeeId == employee.Id)
            .Select(p => (p.Run.PayDate, p.Line.GrossPay, Tds: (p.Line.India?.Statutory ?? []).Where(s => s.Code == IndiaStatutoryCodes.Tds).Sum(s => s.Employee)))
            .Concat((details?.PaidBeforeArgo ?? []).Select(m => (m.Month, m.Gross, m.Tds)))
            .ToList();

        List<(string Name, decimal Amount)> components = lines
            .SelectMany(l => l.India?.Earnings ?? [])
            .GroupBy(e => e.Name, StringComparer.CurrentCulture)
            .Select(g => (g.Key, g.Sum(e => e.Amount)))
            .Where(c => c.Item2 != 0m)
            .ToList();
        decimal beforeArgo = (details?.PaidBeforeArgo ?? []).Sum(m => m.Gross);
        if (beforeArgo != 0m)
            components.Add((string.Empty, beforeArgo));

        decimal exempt = lines.SelectMany(l => l.India?.Earnings ?? []).Where(e => e.Taxable == IndiaTaxTreatment.Exempt).Sum(e => e.Amount);
        DateTime from = employee.StartDate is { } joined && joined.Date > start ? joined.Date : start;
        DateTime to = employee.EndDate is { } left && left.Date < end ? left.Date : end;
        return new IndiaSalaryStatement(employee, taxYear, from, to, working, final,
            details?.EarlierEmployers.Salary ?? 0m, details?.EarlierEmployers.Tds ?? 0m, exempt, components,
            Quarters(months.Select(m => (m.Month, m.Gross))), Quarters(months.Select(m => (m.Month, m.Tds))),
            TaxFree(lines, IndiaSalaryComponent.GratuityId), TaxFree(lines, IndiaSalaryComponent.LeaveNotTakenId), TaxFree(lines, IndiaSalaryComponent.RetrenchmentId));
    }

    // The tax already leaves these parts out of salary, so the statement adds them back and shows them as the section 19(1) deductions they are.
    private static decimal TaxFree(List<PayRunLine> lines, string componentId) =>
        lines.SelectMany(l => l.India?.Earnings ?? [])
            .Where(e => e.Taxable != IndiaTaxTreatment.Exempt && string.Equals(e.ComponentId, componentId, StringComparison.OrdinalIgnoreCase))
            .Sum(e => e.TaxExempt);

    /// <summary>The statement laid out as Form No. 130 Part C numbers its lines, with the year's pay and tax by quarter after it.</summary>
    public static IndiaWorksheet Worksheet(CompanyData data, IndiaSalaryStatement s, ITranslationProvider? translations = null)
    {
        ITranslationProvider t = translations ?? DefaultTranslationProvider.Instance;
        var company = data.Settings.Company;
        IndiaTaxWorking w = s.Working;
        bool old = w.Regime == IndiaTaxRegime.Old;
        string label = $"{s.TaxYear}-{(s.TaxYear + 1) % 100:00}";
        string pan = employeePan(s.Employee);

        var fields = new List<IndiaWorksheetField>
        {
            new(t.Translate("Employer"), company.Name),
            new(t.Translate("Employee"), s.Employee.Name),
            new(t.Translate("Employer's PAN"), IndianIds.Clean(company.India?.Pan)),
            new(t.Translate("Employee's PAN"), pan),
            new(t.Translate("Employer's TAN"), IndianIds.Clean(company.India?.Tan)),
            new(t.Translate("Period with the employer"), string.Format(t.Translate("{0} to {1}"), Date(s.From), Date(s.To))),
            new(t.Translate("Tax year"), label),
            new(t.Translate("Tax regime"), t.Translate(old ? "Old regime" : "New regime")),
        };

        var salary = new List<IndiaWorksheetRow>
        {
            Row("A", t.Translate("Opting out of taxation under section 202(1)?"), t.Translate(old ? "Yes" : "No")),
            Row("1(a)", t.Translate("Salary under section 16"), Money(s.Salary)),
            Row("1(b)", t.Translate("Value of perquisites under section 17"), Money(0m)),
            Row("1(c)", t.Translate("Profits in lieu of salary under section 18"), Money(0m)),
            Row("1(d)", t.Translate("Total"), Money(s.Salary), bold: true),
            Row("1(e)", t.Translate("Salary from other employers, as the employee reported it"), Money(s.EarlierSalary)),
            Row("2(b)", t.Translate("House rent allowance exempt under section 11"), Money(w.HraExempt)),
            Row("2(d)", t.Translate("Other pay exempt under section 11"), Money(s.ExemptPay)),
            Row("2(f)", t.Translate("Total exemption"), Money(s.Exemptions), bold: true),
            Row("3", t.Translate("Salary from this employer"), Money(Math.Max(0m, s.Salary - s.Exemptions)), bold: true),
            Row("4(a)", t.Translate("Tax on employment (Professional Tax)"), Money(w.ProfessionalTax)),
            Row("4(b)", t.Translate("Standard deduction"), Money(w.StandardDeduction)),
        };
        if (s.GratuityTaxFree != 0m)
            salary.Add(Row("", t.Translate("Gratuity free of tax under section 19(1)"), Money(s.GratuityTaxFree)));
        if (s.RetrenchmentTaxFree != 0m)
            salary.Add(Row("", t.Translate("Retrenchment compensation free of tax under section 19(1)"), Money(s.RetrenchmentTaxFree)));
        if (s.LeaveTaxFree != 0m)
            salary.Add(Row("", t.Translate("Leave encashment free of tax under section 19(1)"), Money(s.LeaveTaxFree)));
        salary.AddRange(
        [
            Row("5", t.Translate("Total deductions under section 19(1)"), Money(s.Deductions), bold: true),
            Row("6", t.Translate("Income chargeable under the head \"Salaries\""), Money(s.SalaryIncome), bold: true),
            Row("7(a)", t.Translate("Other income the employee reported"), Money(w.OtherIncome)),
            Row("7(b)", t.Translate("Loss from house property (home loan interest)"), Money(w.HomeLoanInterest)),
            Row("8", t.Translate("Total other income"), Money(w.OtherIncome - w.HomeLoanInterest)),
            Row("9", t.Translate("Gross total income"), Money(s.GrossTotalIncome), bold: true),
        ]);

        var deductions = new List<IndiaWorksheetRow>
        {
            Row("10(a)", t.Translate("Section 123: life insurance, provident fund and other savings"), Money(w.Savings)),
            Row("10(b)", t.Translate("Section 124(3): the employee's own pension contributions"), Money(w.OwnPension)),
            Row("10(d)", t.Translate("Section 126: health insurance"), Money(w.HealthInsurance)),
            Row("11", t.Translate("Total deductions under Chapter VIII"), Money(s.ChapterDeductions), bold: true),
        };

        var tax = new List<IndiaWorksheetRow>
        {
            Row("12", t.Translate("Total taxable income"), Money(w.TaxableIncome), bold: true),
            Row("13", t.Translate("Tax on total income"), Money(w.Tax)),
            Row("14", t.Translate("Rebate under section 156"), Money(w.Rebate)),
            Row("15", t.Translate("Surcharge"), Money(w.Surcharge)),
            Row("16", t.Translate("Health and education cess"), Money(w.Cess)),
            Row("17", t.Translate("Tax payable"), Money(w.TaxForYear), bold: true),
            Row("18", t.Translate("Relief under section 157"), Money(0m)),
            Row("19", t.Translate("Tax taken by other employers, as the employee reported it"), Money(s.EarlierTds)),
            Row("20", t.Translate("Tax collected at source the employee reported"), Money(0m)),
            Row("21", t.Translate("Net tax payable"), Money(s.NetTaxPayable), bold: true),
        };

        var components = s.Components
            .Select(c => Row("", c.Name.Length > 0 ? c.Name : t.Translate("Paid before Argo Books"), Money(c.Amount)))
            .ToList();
        components.Add(Row("", t.Translate("Total"), Money(s.Components.Sum(c => c.Amount)), bold: true));

        string[] quarterNames = [t.Translate("Apr–Jun"), t.Translate("Jul–Sep"), t.Translate("Oct–Dec"), t.Translate("Jan–Mar")];
        var quarters = Enumerable.Range(0, 4)
            .Select(i => new IndiaWorksheetRow("", quarterNames[i], [Money(s.PaidByQuarter[i]), Money(s.TdsByQuarter[i]),
                IndiaSalaryTdsReturns.Filed(data, s.TaxYear, (TdsQuarter)(i + 1))?.Reference ?? ""]))
            .ToList();
        quarters.Add(new IndiaWorksheetRow("", t.Translate("Total"), [Money(s.PaidByQuarter.Sum()), Money(s.TdsByQuarter.Sum()), ""], Bold: true));

        string? estimate = s.Final ? null : t.Translate("March's pay run isn't recorded yet, so the months still to come are estimated from this month's pay.");
        return new IndiaWorksheet
        {
            Title = t.Translate("Salary and tax statement (Form 130 Part C)"),
            Subtitle = string.Format(t.Translate("{0} · tax year {1}"), s.Employee.Name, label),
            Header = Header(data),
            Fields = fields,
            Sections =
            [
                new IndiaWorksheetSection(t.Translate("SALARY"), [t.Translate("Amount")], salary, estimate),
                new IndiaWorksheetSection(t.Translate("DEDUCTIONS UNDER CHAPTER VIII"), [t.Translate("Deductible")], deductions,
                    old ? null : t.Translate("The new regime allows none of these deductions.")),
                new IndiaWorksheetSection(t.Translate("TAX"), [t.Translate("Amount")], tax),
                new IndiaWorksheetSection(t.Translate("PAY BY COMPONENT"), [t.Translate("For the year")], components),
                new IndiaWorksheetSection(t.Translate("PAY AND TAX BY QUARTER"), [t.Translate("Paid"), t.Translate("Tax taken"), t.Translate("Token")], quarters),
            ],
            Footer = string.Format(t.Translate("Form No. 130 Part C (Annexure-I). Parts A and B come from TRACES. Give all three parts to the employee by {0}."), Date(Due(s.TaxYear))),
        };

        static string employeePan(Employee employee) =>
            employee.India?.Pan is { } p && IndianIds.IsPan(p) ? IndianIds.Clean(p) : IndiaSalaryTdsReturns.NoPan;
    }

    /// <summary>The business's name and address, as the worksheets head their page.</summary>
    internal static IReadOnlyList<string> Header(CompanyData data)
    {
        var company = data.Settings.Company;
        string place = string.Join(" ", new[] { company.City, company.PostalCode }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new[] { company.Name, company.Address ?? "", place }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
    }

    private static IReadOnlyList<decimal> Quarters(IEnumerable<(DateTime Month, decimal Amount)> amounts)
    {
        var totals = new decimal[4];
        foreach ((DateTime month, decimal amount) in amounts)
            totals[(int)TdsQuarters.Of(DateOnly.FromDateTime(month)).Quarter - 1] += amount;
        return totals;
    }

    private static IndiaWorksheetRow Row(string number, string label, string value, bool bold = false) => new(number, label, [value], bold);

    // Indian forms print dates day first with hyphens, whatever the computer's own date format is.
    internal static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    internal static string Money(decimal value) => MoneyFormat.Number(value, "INR", 0);
}
