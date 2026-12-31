using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services.Payroll.Ie;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>The order of the summary's columns for amounts taken off pay: Revenue's four, then MyFutureFund, then the pensions.</summary>
    private static readonly string[] IeWithheldOrder =
    [
        IePayrollEngine.IncomeTaxName, IePayrollEngine.UscName, IePayrollEngine.PrsiName, IePayrollEngine.LptName, IePayrollEngine.MyFutureFundName,
        IePayrollEngine.OccupationalPensionName, IePayrollEngine.AvcName, IePayrollEngine.PrsaName, IePayrollEngine.RacName, IePayrollEngine.PeppName,
        IePayrollEngine.IncomeContinuanceName,
    ];

    /// <summary>A company is on Irish payroll when its region is Ireland or any pay run line carries Irish figures.</summary>
    private bool IsIePayroll() =>
        Payroll.PayrollRegions.For(companyData) == Payroll.PayrollRegion.Ireland
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.Ie != null));

    /// <summary>What each employee was paid and had taken off: gross with the benefits in kind that are taxed but never paid, a column per statutory amount, anything else taken off, and net pay.</summary>
    private AccountingTableData GetIePayrollSummaryData()
    {
        List<PayRun> runs = RecordedPayRunsInRange();
        List<PayRunLine> lines = [.. runs.SelectMany(r => r.Lines)];
        List<PayrollStatutoryLine> statutory = [.. lines.SelectMany(l => l.Ie?.Statutory ?? [])];
        List<string> columns = [.. statutory.Where(s => s.Employee != 0m || s.Employer != 0m).Select(s => s.Name).Distinct().OrderBy(IeWithheldRank)];

        var employees = lines
            .GroupBy(l => l.EmployeeId)
            .Select(g => (
                Name: companyData!.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.Last().EmployeeName,
                Gross: g.Sum(l => l.GrossPay),
                Benefits: g.Sum(l => l.NotionalPay),
                Withheld: columns.Select(name => g.SelectMany(l => l.Ie?.Statutory ?? []).Where(s => s.Name == name).Sum(s => s.Employee)).ToList(),
                Net: g.Sum(l => l.NetPay)))
            .Select(e => (e.Name, e.Gross, e.Benefits, e.Withheld, Other: e.Gross - e.Benefits - e.Withheld.Sum() - e.Net, e.Net))
            .OrderBy(e => e.Name)
            .ToList();

        bool hasBenefits = employees.Any(e => e.Benefits != 0m);
        bool hasOther = employees.Any(e => e.Other != 0m);
        List<string> headers = ["Employee", "Gross", .. (hasBenefits ? new[] { _translationProvider.Translate("Benefits in kind") } : []), .. columns,
            .. (hasOther ? new[] { _translationProvider.Translate("Other") } : []), "Net"];

        var data = new AccountingTableData
        {
            Title = "Payroll Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = headers,
            ColumnWidthRatios = [0.2, .. Enumerable.Repeat(0.8 / (headers.Count - 1), headers.Count - 1)]
        };

        List<string> Cells(decimal gross, decimal benefits, IEnumerable<decimal> taken, decimal other, decimal net) =>
        [
            FormatCurrency(gross), .. (hasBenefits ? new[] { FormatCurrency(benefits) } : []), .. taken.Select(FormatCurrency),
            .. (hasOther ? new[] { FormatCurrency(other) } : []), FormatCurrency(net)
        ];

        foreach (var e in employees)
            data.Rows.Add(new AccountingRow { Label = e.Name, Values = Cells(e.Gross, e.Benefits, e.Withheld, e.Other, e.Net) });

        List<string> blank = [.. Enumerable.Repeat("", headers.Count - 1)];
        if (employees.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = [.. blank] });

        decimal gross = employees.Sum(e => e.Gross);
        decimal benefits = employees.Sum(e => e.Benefits);
        decimal employer = statutory.Sum(s => s.Employer);

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [.. blank] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values = Cells(gross, benefits, columns.Select((_, i) => employees.Sum(e => e.Withheld[i])), employees.Sum(e => e.Other), employees.Sum(e => e.Net)),
            RowType = AccountingRowType.TotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Employer contributions",
            Values =
            [
                "",
                .. (hasBenefits ? new[] { "" } : []),
                .. columns.Select(name => statutory.Where(s => s.Name == name).Sum(s => s.Employer) is var share and not 0m ? FormatCurrency(share) : ""),
                .. (hasOther ? new[] { "" } : []),
                ""
            ]
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total payroll cost",
            Values = [FormatCurrency(gross - benefits + employer), .. blank.Skip(1)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Footnote = runs.Count == 1 ? "From 1 pay run." : $"From {runs.Count} pay runs.";
        return data;
    }

    /// <summary>What Revenue is owed, with income tax, USC, PRSI and LPT beneath it, then NAERSA, then each pension provider once however many pensions it holds.</summary>
    private AccountingTableData GetIePayrollRemittanceData()
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Remittance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Agency", "Withheld", "Employer", "Total"],
            ColumnWidthRatios = [0.46, 0.18, 0.18, 0.18]
        };

        List<PayRun> runs = RecordedPayRunsInRange();
        List<PayrollStatutoryLine> statutory = [.. runs.SelectMany(r => r.Lines).SelectMany(l => l.Ie?.Statutory ?? [])];

        List<string> Amounts(IEnumerable<PayrollStatutoryLine> part)
        {
            decimal withheld = part.Sum(s => s.Employee);
            decimal employer = part.Sum(s => s.Employer);
            return [FormatCurrency(withheld), FormatCurrency(employer), FormatCurrency(withheld + employer)];
        }

        static bool Owes(IEnumerable<PayrollStatutoryLine> part) => part.Sum(s => s.Employee) != 0m || part.Sum(s => s.Employer) != 0m;

        List<PayrollStatutoryLine> revenue = [.. statutory.Where(s => s.AgencyId == IeAgencies.Revenue)];
        if (Owes(revenue))
        {
            data.Rows.Add(new AccountingRow { Label = IeAgencies.Name(IeAgencies.Revenue), Values = Amounts(revenue) });
            foreach (IGrouping<string, PayrollStatutoryLine> part in revenue.GroupBy(s => s.Name).OrderBy(g => IeWithheldRank(g.Key)).Where(Owes))
                data.Rows.Add(new AccountingRow { Label = part.Key, Values = Amounts(part), IndentLevel = 1 });
        }

        List<PayrollStatutoryLine> naersa = [.. statutory.Where(s => s.AgencyId == IeAgencies.Naersa)];
        if (Owes(naersa))
            data.Rows.Add(new AccountingRow { Label = IeAgencies.Name(IeAgencies.Naersa), Values = Amounts(naersa) });

        // A provider holding several employees' pensions is paid once, so its name joins them rather than each pension's id.
        var providers = statutory
            .Where(s => IeAgencies.IsPension(s.AgencyId))
            .GroupBy(s => (s.AgencyName is { Length: > 0 } name ? name : s.Name).Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(Owes)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);
        foreach (IGrouping<string, PayrollStatutoryLine> provider in providers)
            data.Rows.Add(new AccountingRow { Label = provider.Key, Values = Amounts(provider) });

        if (data.Rows.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = ["", "", ""] });

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow { Label = "Total to remit", Values = Amounts(statutory), RowType = AccountingRowType.GrandTotalRow });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow { Label = $"Pay runs included: {runs.Count}", Values = ["", "", ""], RowType = AccountingRowType.DataRow });
        return data;
    }

    private static int IeWithheldRank(string name)
    {
        int rank = Array.IndexOf(IeWithheldOrder, name);
        return rank < 0 ? IeWithheldOrder.Length : rank;
    }
}
