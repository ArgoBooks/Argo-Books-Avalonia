using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class AccountingReportIndiaPayrollTests
{
    private static ReportFilters Filters() => new() { StartDate = new DateTime(2026, 4, 1), EndDate = new DateTime(2027, 3, 31) };

    private static CompanyData IndiaData(bool withRun = true)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        if (withRun)
            data.PayRuns.Add(IndiaSampleRun.RecordedRun());
        return data;
    }

    private static string[] Row(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.ToArray();

    [Fact]
    public void Summary_has_the_Indian_columns_and_the_December_figures()
    {
        var d = new AccountingReportDataService(IndiaData(), Filters()).GetReportData(AccountingReportType.PayrollSummary);

        Assert.Equal(["Employee", "Gross", "PF", "ESI", "Professional Tax", "Labour Welfare Fund", "Income tax (TDS)", "Recoveries", "Net"], d.ColumnHeaders);
        Assert.Equal(["$52,000.00", "$3,000.00", "$0.00", "$200.00", "$0.00", "$0.00", "$0.00", "$48,800.00"], Row(d, "Rahul Sharma"));
        Assert.Equal(["$125,000.00", "$3,000.00", "$0.00", "$200.00", "$25.00", "$8,125.00", "$0.00", "$113,650.00"], Row(d, "Priya Nair"));
        Assert.Equal(["$19,500.00", "$1,860.00", "$117.00", "$0.00", "$25.00", "$0.00", "$0.00", "$17,498.00"], Row(d, "Sneha Patil"));
        Assert.Equal(["$250,505.00", "$12,772.00", "$425.00", "$800.00", "$125.00", "$8,125.00", "$0.00", "$228,258.00"], Row(d, "Total"));
        // Employer PF here is the 12,772 split between pension and PF, plus EDLI 532 and the admin charge 532, all paid to EPFO.
        Assert.Equal(["", "$13,836.00", "$1,835.00", "", "$375.00", "", "", ""], Row(d, "Employer contributions"));
        Assert.Equal("$266,551.00", Row(d, "Total payroll cost")[0]);
    }

    [Fact]
    public void Summary_takes_a_settlements_recoveries_off_gross_with_the_deductions()
    {
        var data = IndiaData();
        var sneha = data.PayRuns[0].Lines.Single(l => l.EmployeeName == "Sneha Patil");
        sneha.India!.Recoveries = [new() { Code = "advance", Name = "Advances recovered", Amount = 1_000m }];
        sneha.NetPay -= 1_000m;

        var d = new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollSummary);

        // 19,500 less PF 1,860, ESI 117, the welfare fund's 25 and the 1,000 advance is the 16,498 paid.
        Assert.Equal(["$19,500.00", "$1,860.00", "$117.00", "$0.00", "$25.00", "$0.00", "$1,000.00", "$16,498.00"], Row(d, "Sneha Patil"));
        Assert.Equal("$1,000.00", Row(d, "Total")[6]);
    }

    [Fact]
    public void Remittance_has_one_row_per_body()
    {
        var d = new AccountingReportDataService(IndiaData(), Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        Assert.Equal(["$12,772.00", "$13,836.00", "$26,608.00"], Row(d, "EPFO"));
        Assert.Equal(["$425.00", "$1,835.00", "$2,260.00"], Row(d, "ESIC"));
        Assert.Equal(["$8,125.00", "$0.00", "$8,125.00"], Row(d, "Income Tax Department"));
        Assert.Equal(["$125.00", "$375.00", "$500.00"], Row(d, "Maharashtra Labour Welfare Fund"));
        Assert.Equal(["$800.00", "$0.00", "$800.00"], Row(d, "Maharashtra Professional Tax"));
        Assert.Equal(["$22,247.00", "$16,046.00", "$38,293.00"], Row(d, "Total to remit"));
        Assert.Contains(d.Rows, r => r.Label == "Pay runs included: 1");
    }

    [Fact]
    public void An_Indian_company_with_no_runs_still_gets_the_Indian_columns()
    {
        var d = new AccountingReportDataService(IndiaData(withRun: false), Filters()).GetReportData(AccountingReportType.PayrollSummary);

        Assert.Equal("Professional Tax", d.ColumnHeaders[4]);
        Assert.Contains(d.Rows, r => r.Label == "No payroll in this period");
    }

    [Fact]
    public void Indian_lines_with_no_country_set_are_still_reported_as_Indian()
    {
        var data = IndiaData();
        data.Settings.Company.Country = "";

        var d = new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Equal(["$22,247.00", "$16,046.00", "$38,293.00"], Row(d, "Total to remit"));
    }
}
