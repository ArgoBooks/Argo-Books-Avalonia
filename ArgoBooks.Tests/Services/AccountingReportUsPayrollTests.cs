using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using Xunit;

namespace ArgoBooks.Tests.Services;

public class AccountingReportUsPayrollTests
{
    private static ReportFilters Filters() => new() { StartDate = new DateTime(2026, 1, 1), EndDate = new DateTime(2026, 12, 31) };

    private static UsTaxLine Tax(string code, string agencyId, string agency, decimal employee, decimal employer = 0m) =>
        new() { Code = code, Name = code, AgencyId = agencyId, AgencyName = agency, Employee = employee, Employer = employer };

    private static PayRunLine Line(string id, decimal gross, decimal net, params UsTaxLine[] taxes) => new()
    {
        EmployeeId = id,
        EmployeeName = id,
        GrossPay = gross,
        NetPay = net,
        Us = new UsPayLine
        {
            Taxes = [.. taxes],
            Deductions = [new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 100m }],
        },
    };

    private static CompanyData UsData()
    {
        var data = new CompanyData();
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-1",
            PayDate = new DateTime(2026, 8, 7),
            Status = PayRunStatus.Approved,
            Lines =
            {
                Line("Ann", 2000m, 1500m,
                    Tax("federal", "irs", "IRS", 150m),
                    Tax("state:CA", "state:CA", "California EDD", 80m),
                    Tax("local:NYC", "local:NYC", "NYC Finance", 20m),
                    Tax("social-security", "irs", "IRS", 124m, 124m),
                    Tax("medicare", "irs", "IRS", 29m, 29m),
                    Tax("futa", "irs", "IRS", 0m, 12m),
                    Tax("sui:CA", "sui:CA", "California EDD (unemployment)", 0m, 20m),
                    Tax("program:CA:sdi", "state:CA", "California EDD", 17m, 0m)),
                Line("Bob", 1000m, 800m,
                    Tax("federal", "irs", "IRS", 50m),
                    Tax("social-security", "irs", "IRS", 62m, 62m),
                    Tax("medicare", "irs", "IRS", 14.50m, 14.50m)),
            },
        });
        return data;
    }

    private static string[] Row(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.ToArray();

    [Fact]
    public void Summary_US_company_has_the_US_columns()
    {
        var d = new AccountingReportDataService(UsData(), Filters()).GetReportData(AccountingReportType.PayrollSummary);
        Assert.Equal(["Employee", "Gross", "Federal income tax", "State income tax", "Local income tax", "Social Security", "Medicare", "Other", "Deductions", "Net"], d.ColumnHeaders);
        // Ann: other = 17 program + 0 employee unemployment; deductions 100; net 1500.
        Assert.Equal(["$2,000.00", "$150.00", "$80.00", "$20.00", "$124.00", "$29.00", "$17.00", "$100.00", "$1,500.00"], Row(d, "Ann"));
        Assert.Equal(["$1,000.00", "$50.00", "$0.00", "$0.00", "$62.00", "$14.50", "$0.00", "$100.00", "$800.00"], Row(d, "Bob"));
        // Totals: gross 3000, federal 200, state 80, local 20, SS 186, Medicare 43.50, other 17, deductions 200, net 2300.
        Assert.Equal(["$3,000.00", "$200.00", "$80.00", "$20.00", "$186.00", "$43.50", "$17.00", "$200.00", "$2,300.00"], Row(d, "Total"));
    }

    [Fact]
    public void Remittance_US_company_groups_by_agency_with_withheld_and_employer()
    {
        var d = new AccountingReportDataService(UsData(), Filters()).GetReportData(AccountingReportType.PayrollRemittance);
        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        // IRS excluding FUTA: withheld 150+50+124+62+29+14.50 = 429.50; employer 124+62+29+14.50 = 229.50.
        Assert.Equal(["$429.50", "$229.50", "$659.00"], Row(d, "IRS"));
        Assert.Equal(["$0.00", "$12.00", "$12.00"], Row(d, "IRS (FUTA)"));
        // California EDD: state 80 + SDI 17 withheld.
        Assert.Equal(["$97.00", "$0.00", "$97.00"], Row(d, "California EDD"));
        Assert.Equal(["$0.00", "$20.00", "$20.00"], Row(d, "California EDD (unemployment)"));
        Assert.Equal(["$20.00", "$0.00", "$20.00"], Row(d, "NYC Finance"));
        // Each employee's $100 401(k) deferral is owed to the plan.
        Assert.Equal(["$200.00", "$0.00", "$200.00"], Row(d, "401(k) plan"));
        // 429.50 + 97 + 20 + 200 withheld = 746.50; employer 229.50 + 12 + 20 = 261.50; total 1,008.
        Assert.Equal(["$746.50", "$261.50", "$1,008.00"], Row(d, "Total to remit"));
    }

    [Fact]
    public void Remittance_total_matches_the_balance_sheets_payroll_remittances_owing()
    {
        var data = UsData();
        var line = data.PayRuns[0].Lines[0];
        line.Us!.Deductions.Add(new UsDeductionLine { Kind = UsDeductionKind.Hsa, Amount = 30m });
        line.Us.EmployerHsa = 25m;

        var d = new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        // The HSA provider gets the $30 from pay and the employer's $25.
        Assert.Equal(["$30.00", "$25.00", "$55.00"], Row(d, "HSA provider"));
        var owing = PayrollBooks.OwingAsOf(data, new DateTime(2026, 12, 31)).Sum(o => o.Amount);
        Assert.Equal(1_063m, owing);
        Assert.Equal(["$776.50", "$286.50", "$1,063.00"], Row(d, "Total to remit"));
    }

    [Fact]
    public void Remittance_a_voided_run_and_its_reversal_cancel_out_plans_included()
    {
        var data = UsData();
        var original = data.PayRuns[0];
        original.Status = PayRunStatus.Void;
        var reversal = new PayRun
        {
            Id = "PR-2",
            PayDate = original.PayDate,
            Status = PayRunStatus.Approved,
            VoidsPayRunId = original.Id,
        };
        foreach (var l in original.Lines)
        {
            reversal.Lines.Add(new PayRunLine
            {
                EmployeeId = l.EmployeeId,
                EmployeeName = l.EmployeeName,
                GrossPay = -l.GrossPay,
                NetPay = -l.NetPay,
                Us = new UsPayLine
                {
                    Taxes = [.. l.Us!.Taxes.Select(t => Tax(t.Code, t.AgencyId, t.AgencyName, -t.Employee, -t.Employer))],
                    Deductions = [.. l.Us.Deductions.Select(x => new UsDeductionLine { Kind = x.Kind, Amount = -x.Amount })],
                },
            });
        }
        data.PayRuns.Add(reversal);

        var d = new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Contains(d.Rows, r => r.Label == "No payroll in this period");
        Assert.DoesNotContain(d.Rows, r => r.Label == "401(k) plan");
        Assert.Equal(["$0.00", "$0.00", "$0.00"], Row(d, "Total to remit"));
    }

    [Fact]
    public void Canadian_company_keeps_the_Canadian_reports()
    {
        var data = new CompanyData();
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-1",
            PayDate = new DateTime(2026, 8, 7),
            Status = PayRunStatus.Approved,
            Lines = { new PayRunLine { EmployeeId = "E", Province = "ON", GrossPay = 2000m, CppEmployee = 100m, FederalTax = 200m, NetPay = 1700m } },
        });
        var service = new AccountingReportDataService(data, Filters());
        Assert.Equal(["Employee", "Gross Pay", "CPP/QPP", "EI/QPIP", "Income Tax", "Net Pay"], service.GetReportData(AccountingReportType.PayrollSummary).ColumnHeaders);
        Assert.Empty(service.GetReportData(AccountingReportType.PayrollRemittance).ColumnHeaders);
    }
}
