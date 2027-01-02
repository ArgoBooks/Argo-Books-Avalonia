using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>Every run but drafts paid in the range, so a voided run and its reversal cancel out.</summary>
    private List<PayRun> RecordedPayRunsInRange() =>
        (companyData?.PayRuns ?? [])
            .Where(r => r.Status != PayRunStatus.Draft && IsInDateRange(r.PayDate))
            .OrderBy(r => r.PayDate)
            .ToList();

    /// <summary>What each employee was paid and had taken off, a column per amount taken off pay, with the employer's shares below and under Employer only for amounts such as SDL that nothing comes off pay for.</summary>
    private AccountingTableData StatutoryPayrollSummary(Func<PayRunLine, List<PayrollStatutoryLine>?> lines)
    {
        var runs = RecordedPayRunsInRange();
        var statutory = runs.SelectMany(r => r.Lines).SelectMany(l => lines(l) ?? []).ToList();
        var withheld = statutory.Where(s => s.Employee != 0m).Select(s => s.Name).Distinct().ToList();
        var withEmployerShare = statutory.Where(s => s.Employer != 0m).Select(s => s.Name).ToHashSet();
        var employerOnly = statutory.Where(s => !withheld.Contains(s.Name) && withEmployerShare.Contains(s.Name)).ToList();
        var hasEmployerOnly = employerOnly.Count > 0;

        List<string> headers = ["Employee", "Gross", .. withheld, "Net"];
        if (hasEmployerOnly)
            headers.Add(_translationProvider.Translate("Employer only"));

        var data = new AccountingTableData
        {
            Title = "Payroll Summary",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = headers,
            ColumnWidthRatios = [0.2, .. Enumerable.Repeat(0.8 / (headers.Count - 1), headers.Count - 1)]
        };

        var employees = runs
            .SelectMany(r => r.Lines)
            .GroupBy(l => l.EmployeeId)
            .Select(g => (
                Name: companyData!.Employees.FirstOrDefault(e => e.Id == g.Key)?.Name ?? g.Last().EmployeeName,
                Gross: g.Sum(l => l.GrossPay),
                Withheld: withheld.Select(name => g.Sum(l => (lines(l) ?? []).Where(s => s.Name == name).Sum(s => s.Employee))).ToList(),
                Net: g.Sum(l => l.NetPay)))
            .OrderBy(e => e.Name)
            .ToList();

        List<string> Cells(decimal gross, IEnumerable<decimal> taken, decimal net) =>
            [FormatCurrency(gross), .. taken.Select(FormatCurrency), FormatCurrency(net), .. (hasEmployerOnly ? new[] { "" } : [])];

        foreach (var e in employees)
            data.Rows.Add(new AccountingRow { Label = e.Name, Values = Cells(e.Gross, e.Withheld, e.Net) });

        var blank = Enumerable.Repeat("", headers.Count - 1).ToList();
        if (employees.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = [.. blank] });

        var gross = employees.Sum(e => e.Gross);
        var employer = statutory.Sum(s => s.Employer);

        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = [.. blank] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total",
            Values = Cells(gross, withheld.Select((_, i) => employees.Sum(e => e.Withheld[i])), employees.Sum(e => e.Net)),
            RowType = AccountingRowType.TotalRow
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Employer contributions",
            Values =
            [
                "",
                .. withheld.Select(name => withEmployerShare.Contains(name) ? FormatCurrency(statutory.Where(s => s.Name == name).Sum(s => s.Employer)) : ""),
                "",
                .. (hasEmployerOnly ? new[] { FormatCurrency(employerOnly.Sum(s => s.Employer)) } : [])
            ]
        });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total payroll cost",
            Values = [FormatCurrency(gross + employer), .. blank.Skip(1)],
            RowType = AccountingRowType.SubtotalRow
        });

        data.Footnote = runs.Count == 1 ? "From 1 pay run." : $"From {runs.Count} pay runs.";
        return data;
    }

    /// <summary>What each body is owed, one row each, from the same pay runs as the summary.</summary>
    private AccountingTableData StatutoryPayrollRemittance(Func<PayRunLine, List<PayrollStatutoryLine>?> lines)
    {
        var data = new AccountingTableData
        {
            Title = "Payroll Remittance",
            Subtitle = GetCurrencySubtitle(),
            ColumnHeaders = ["Agency", "Withheld", "Employer", "Total"],
            ColumnWidthRatios = [0.46, 0.18, 0.18, 0.18]
        };

        var runs = RecordedPayRunsInRange();
        var agencies = runs
            .SelectMany(r => r.Lines)
            .SelectMany(l => lines(l) ?? [])
            .GroupBy(s => s.AgencyId)
            .Select(g => (
                Name: g.First().AgencyName,
                Withheld: g.Sum(s => s.Employee),
                Employer: g.Sum(s => s.Employer)))
            .Where(a => a.Withheld != 0m || a.Employer != 0m)
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .ToList();

        foreach (var a in agencies)
        {
            data.Rows.Add(new AccountingRow
            {
                Label = a.Name,
                Values = [FormatCurrency(a.Withheld), FormatCurrency(a.Employer), FormatCurrency(a.Withheld + a.Employer)]
            });
        }

        if (agencies.Count == 0)
            data.Rows.Add(new AccountingRow { Label = "No payroll in this period", Values = ["", "", ""] });

        var withheld = agencies.Sum(a => a.Withheld);
        var employerTotal = agencies.Sum(a => a.Employer);
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.SeparatorLine, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow
        {
            Label = "Total to remit",
            Values = [FormatCurrency(withheld), FormatCurrency(employerTotal), FormatCurrency(withheld + employerTotal)],
            RowType = AccountingRowType.GrandTotalRow
        });
        data.Rows.Add(new AccountingRow { RowType = AccountingRowType.BlankRow, Values = ["", "", ""] });
        data.Rows.Add(new AccountingRow { Label = $"Pay runs included: {runs.Count}", Values = ["", "", ""], RowType = AccountingRowType.DataRow });
        return data;
    }
}
