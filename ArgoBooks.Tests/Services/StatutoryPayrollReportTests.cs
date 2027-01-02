using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The Payroll Summary and Payroll Remittance reports for South African, Singapore and Irish payroll, which have a column or row for each amount owed to government.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class StatutoryPayrollReportTests
{
    private static readonly DateTime December = new(2026, 12, 31);

    private static ReportFilters Filters() => new() { StartDate = new DateTime(2026, 1, 1), EndDate = December };

    private static string[] Row(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.ToArray();

    private static PayrollStatutoryLine Statutory(string name, string agencyId, string agencyName, decimal employee, decimal employer = 0m) =>
        new() { Code = name.ToLowerInvariant(), Name = name, AgencyId = agencyId, AgencyName = agencyName, Employee = employee, Employer = employer };

    private static PayRunLine SgLine(string id, string name, decimal gross, decimal net, params PayrollStatutoryLine[] statutory) =>
        new() { EmployeeId = id, EmployeeName = name, GrossPay = gross, NetPay = net, Sg = new SgPayLine { Statutory = [.. statutory] } };

    private static PayRunLine Daniel() => SgLine("EMP-2", "Daniel Lim", 3000m, 2399m,
        Statutory("CPF", "cpf", "CPF Board", 600m, 510m), Statutory("CDAC", "cpf", "CPF Board", 1m), Statutory("SDL", "cpf", "CPF Board", 0m, 7.5m));

    /// <summary>December 2026 for Wei Ling and Daniel with CPF and CDAC taken off and the employer's CPF and SDL on top, a voided run of Daniel's with its reversal, and a draft that counts nowhere.</summary>
    private static CompanyData Singapore()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Singapore";
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = December, Status = PayRunStatus.Approved,
            Lines =
            [
                SgLine("EMP-1", "Wei Ling Tan", 5000m, 3998m,
                    Statutory("CPF", "cpf", "CPF Board", 1000m, 850m), Statutory("CDAC", "cpf", "CPF Board", 2m), Statutory("SDL", "cpf", "CPF Board", 0m, 11.25m)),
                Daniel(),
            ]
        });

        var voided = Daniel();
        var reversal = Daniel();
        reversal.GrossPay = -reversal.GrossPay;
        reversal.NetPay = -reversal.NetPay;
        reversal.Sg!.Statutory = reversal.Sg.Statutory.Select(s => s.Negated()).ToList();
        data.PayRuns.Add(new PayRun { Id = "PR-0002", PayDate = new DateTime(2026, 11, 30), Status = PayRunStatus.Void, Lines = [voided] });
        data.PayRuns.Add(new PayRun { Id = "PR-0003", PayDate = new DateTime(2026, 11, 30), Status = PayRunStatus.Approved, VoidsPayRunId = "PR-0002", Lines = [reversal] });

        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0004", PayDate = December, Status = PayRunStatus.Draft,
            Lines = [SgLine("EMP-1", "Wei Ling Tan", 9000m, 9000m, Statutory("ECF", "cpf", "CPF Board", 5m, 5m))]
        });
        return data;
    }

    [Fact]
    public void SingaporeSummary_HasAColumnForEachAmountTakenOffPay_AndTheEmployersSharesBelow()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);

        var d = new AccountingReportDataService(Singapore(), Filters()).GetReportData(AccountingReportType.PayrollSummary);

        Assert.Equal("Payroll Summary", d.Title);
        Assert.Equal(["Employee", "Gross", "CPF", "CDAC", "Net", "Employer only"], d.ColumnHeaders);
        Assert.Equal(d.ColumnHeaders.Count, d.ColumnWidthRatios.Count);
        Assert.Equal(["$3,000.00", "$600.00", "$1.00", "$2,399.00", ""], Row(d, "Daniel Lim"));
        Assert.Equal(["$5,000.00", "$1,000.00", "$2.00", "$3,998.00", ""], Row(d, "Wei Ling Tan"));
        Assert.Equal(["$8,000.00", "$1,600.00", "$3.00", "$6,397.00", ""], Row(d, "Total"));
        // The employer's CPF sits under CPF, and SDL, which nothing is taken off pay for, under Employer only.
        Assert.Equal(["", "$1,360.00", "", "", "$18.75"], Row(d, "Employer contributions"));
        Assert.Equal(["$9,378.75", "", "", "", ""], Row(d, "Total payroll cost"));
        Assert.Equal("From 3 pay runs.", d.Footnote);
    }

    [Fact]
    public void SingaporeRemittance_HasOneRowPerBody()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);
        var data = Singapore();
        data.PayRuns[0].Lines.Add(SgLine("EMP-3", "Rizal Hassan", 2000m, 1596m,
            Statutory("CPF", "cpf", "CPF Board", 400m, 340m), Statutory("MBMF", "muis", "MUIS", 4m), Statutory("SDL", "cpf", "CPF Board", 0m, 5m)));

        var d = new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Equal("Payroll Remittance", d.Title);
        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        Assert.Equal(["$2,003.00", "$1,723.75", "$3,726.75"], Row(d, "CPF Board"));
        Assert.Equal(["$4.00", "$0.00", "$4.00"], Row(d, "MUIS"));
        Assert.Equal(["$2,007.00", "$1,723.75", "$3,730.75"], Row(d, "Total to remit"));
        Assert.Contains(d.Rows, r => r.Label == "Pay runs included: 3");
    }

    [Fact]
    public void ASingaporeCompanyWithNoRuns_GetsTheSingaporeReport_OnceSingaporePayrollIsReleased()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Singapore";

        AccountingTableData Summary() => new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollSummary);

        using (new PayrollReleaseScope(southAfrica: false, singapore: false))
        {
            Assert.Equal(["Employee", "Gross Pay", "CPP/QPP", "EI/QPIP", "Income Tax", "Net Pay"], Summary().ColumnHeaders);
        }

        Assert.Equal(["Employee", "Gross", "Net"], Summary().ColumnHeaders);
        Assert.Contains(Summary().Rows, r => r.Label == "No payroll in this period");
    }

    private static PayRunLine IeLine(string id, string name, decimal gross, decimal net, params PayrollStatutoryLine[] statutory) =>
        new() { EmployeeId = id, EmployeeName = name, GrossPay = gross, NetPay = net, Ie = new IePayLine { Statutory = [.. statutory] } };

    private static PayRunLine Siobhan() => IeLine("EMP-4", "Siobhán Walsh", 650m, 553.50m,
        Statutory(IePayrollEngine.IncomeTaxName, IeAgencies.Revenue, "Revenue", 48.26m), Statutory(IePayrollEngine.UscName, IeAgencies.Revenue, "Revenue", 10.21m),
        Statutory(IePayrollEngine.PrsiName, IeAgencies.Revenue, "Revenue", 28.28m, 74.10m), Statutory(IePayrollEngine.MyFutureFundName, IeAgencies.Naersa, "NAERSA", 9.75m, 9.75m));

    /// <summary>December 2026 for Cian and Siobhán with Revenue's four parts, MyFutureFund and Cian's PRSA, a voided run of Siobhán's with its reversal, and a draft that counts nowhere.</summary>
    private static CompanyData Ireland()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = December, Status = PayRunStatus.Approved,
            Lines =
            [
                IeLine("EMP-2", "Cian Murphy", 3750m, 2923.80m,
                    Statutory(IePayrollEngine.IncomeTaxName, IeAgencies.Revenue, "Revenue", 358.33m), Statutory(IePayrollEngine.UscName, IeAgencies.Revenue, "Revenue", 72.24m),
                    Statutory(IePayrollEngine.PrsiName, IeAgencies.Revenue, "Revenue", 163.13m, 427.50m), Statutory(IePayrollEngine.LptName, IeAgencies.Revenue, "Revenue", 45m),
                    Statutory(IePayrollEngine.PrsaName, IeAgencies.Pension("PEN-CIAN-PRSA"), "Galway Bay PRSA", 187.50m, 112.50m)),
                Siobhan(),
            ]
        });

        var voided = Siobhan();
        var reversal = Siobhan();
        reversal.GrossPay = -reversal.GrossPay;
        reversal.NetPay = -reversal.NetPay;
        reversal.Ie!.Statutory = reversal.Ie.Statutory.Select(s => s.Negated()).ToList();
        data.PayRuns.Add(new PayRun { Id = "PR-0002", PayDate = new DateTime(2026, 11, 27), Status = PayRunStatus.Void, Lines = [voided] });
        data.PayRuns.Add(new PayRun { Id = "PR-0003", PayDate = new DateTime(2026, 11, 27), Status = PayRunStatus.Approved, VoidsPayRunId = "PR-0002", Lines = [reversal] });

        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0004", PayDate = December, Status = PayRunStatus.Draft,
            Lines = [IeLine("EMP-4", "Siobhán Walsh", 9000m, 9000m, Statutory(IePayrollEngine.AvcName, IeAgencies.Pension("PEN-X"), "Other", 5m, 5m))]
        });
        return data;
    }

    [Fact]
    public void IrishSummary_HasAColumnForEachAmountTakenOffPay_InRevenuesOrder_AndTheEmployersSharesBelow()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: true);

        var d = new AccountingReportDataService(Ireland(), Filters()).GetReportData(AccountingReportType.PayrollSummary);

        Assert.Equal("Payroll Summary", d.Title);
        Assert.Equal(["Employee", "Gross", "Income tax", "USC", "PRSI", "Local Property Tax", "MyFutureFund", "PRSA", "Net"], d.ColumnHeaders);
        Assert.Equal(d.ColumnHeaders.Count, d.ColumnWidthRatios.Count);
        Assert.Equal(["$3,750.00", "$358.33", "$72.24", "$163.13", "$45.00", "$0.00", "$187.50", "$2,923.80"], Row(d, "Cian Murphy"));
        Assert.Equal(["$650.00", "$48.26", "$10.21", "$28.28", "$0.00", "$9.75", "$0.00", "$553.50"], Row(d, "Siobhán Walsh"));
        Assert.Equal(["$4,400.00", "$406.59", "$82.45", "$191.41", "$45.00", "$9.75", "$187.50", "$3,477.30"], Row(d, "Total"));
        Assert.Equal(["", "", "", "$501.60", "", "$9.75", "$112.50", ""], Row(d, "Employer contributions"));
        Assert.Equal("$5,023.85", Row(d, "Total payroll cost")[0]);
        Assert.Equal("From 3 pay runs.", d.Footnote);
    }

    [Fact]
    public void IrishRemittance_OwesRevenueWithItsPartsBeneath_ThenNaersa_ThenThePensionProvider()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: true);

        var d = new AccountingReportDataService(Ireland(), Filters()).GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Equal("Payroll Remittance", d.Title);
        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        Assert.Equal(["$725.45", "$501.60", "$1,227.05"], Row(d, "Revenue"));
        Assert.Equal(["$191.41", "$501.60", "$693.01"], Row(d, "PRSI"));
        Assert.Equal(1, d.Rows.Single(r => r.Label == "PRSI").IndentLevel);
        Assert.Equal(["$9.75", "$9.75", "$19.50"], Row(d, "NAERSA"));
        Assert.Equal(["$187.50", "$112.50", "$300.00"], Row(d, "Galway Bay PRSA"));
        Assert.Equal(["$922.70", "$623.85", "$1,546.55"], Row(d, "Total to remit"));
        Assert.Contains(d.Rows, r => r.Label == "Pay runs included: 3");
    }

    [Fact]
    public void AnIrishCompanyWithNoRuns_GetsTheIrishReport_OnceIrishPayrollIsReleased()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Ireland";

        AccountingTableData Summary() => new AccountingReportDataService(data, Filters()).GetReportData(AccountingReportType.PayrollSummary);

        using (new PayrollReleaseScope(ireland: false))
        {
            Assert.Equal(["Employee", "Gross Pay", "CPP/QPP", "EI/QPIP", "Income Tax", "Net Pay"], Summary().ColumnHeaders);
        }

        using (new PayrollReleaseScope(ireland: true))
        {
            Assert.Equal(["Employee", "Gross", "Net"], Summary().ColumnHeaders);
            Assert.Contains(Summary().Rows, r => r.Label == "No payroll in this period");
        }
    }

    [Fact]
    public void SouthAfricanReports_ShowPayeAndUif_AndOneRowPerBody()
    {
        using var _ = new PayrollReleaseScope(southAfrica: true, singapore: false);
        var data = new CompanyData();
        data.Settings.Company.Country = "South Africa";
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0001", PayDate = December, Status = PayRunStatus.Approved,
            Lines =
            [
                new PayRunLine
                {
                    EmployeeId = "EMP-1", EmployeeName = "Thandi Nkosi", GrossPay = 10000m, NetPay = 8800m,
                    Za = new ZaPayLine
                    {
                        Statutory =
                        [
                            Statutory("PAYE", "sars", "SARS", 900m),
                            Statutory("UIF", "sars", "SARS", 100m, 100m),
                            Statutory("SDL", "sars", "SARS", 0m, 100m),
                            Statutory("Pension", "fund:pension", "Staff Pension Fund", 200m, 200m),
                        ]
                    }
                }
            ]
        });
        var service = new AccountingReportDataService(data, Filters());

        var summary = service.GetReportData(AccountingReportType.PayrollSummary);
        var remittance = service.GetReportData(AccountingReportType.PayrollRemittance);

        Assert.Equal(["Employee", "Gross", "PAYE", "UIF", "Pension", "Net", "Employer only"], summary.ColumnHeaders);
        Assert.Equal(["", "", "$100.00", "$200.00", "", "$100.00"], Row(summary, "Employer contributions"));
        Assert.Equal(["$1,000.00", "$200.00", "$1,200.00"], Row(remittance, "SARS"));
        Assert.Equal(["$200.00", "$200.00", "$400.00"], Row(remittance, "Staff Pension Fund"));
    }
}
