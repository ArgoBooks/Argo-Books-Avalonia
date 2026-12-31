using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Tests.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>The Payroll Summary and Payroll Remittance reports for Corrib Bakehouse's January 2027: five weekly runs and the monthly run (design 3.2 to 3.4).</summary>
public class AccountingReportIePayrollTests
{
    private static ReportFilters January() => new() { StartDate = new DateTime(2027, 1, 1), EndDate = new DateTime(2027, 1, 31) };

    private static string[] Row(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.ToArray();

    // The report shows euro only once exchange rates for them are loaded, so the amounts are kept in US dollars to read the same on every machine.
    private static AccountingTableData Report(IeBooksScene scene, AccountingReportType type)
    {
        scene.Data.Settings.Localization.Currency = "USD";
        return new AccountingReportDataService(scene.Data, January()).GetReportData(type);
    }

    [Fact]
    public void Summary_TakesTheCarOffGrossAndEachDeductionInRevenuesOrder_SoEveryRowAddsUpToNetPay()
    {
        using var scene = new IeBooksScene();

        AccountingTableData d = Report(scene, AccountingReportType.PayrollSummary);

        Assert.Equal(["Employee", "Gross", "Benefits in kind", "Income tax", "USC", "PRSI", "Local Property Tax", "MyFutureFund", "PRSA", "Net"], d.ColumnHeaders);
        Assert.Equal(d.ColumnHeaders.Count, d.ColumnWidthRatios.Count);
        Assert.Equal(["$5,337.50", "$337.50", "$1,005.83", "$119.87", "$232.18", "$0.00", "$0.00", "$0.00", "$3,642.12"], Row(d, "Aoife Brennan"));
        Assert.Equal(["$3,750.00", "$0.00", "$358.33", "$72.24", "$163.13", "$45.00", "$0.00", "$187.50", "$2,923.80"], Row(d, "Cian Murphy"));
        Assert.Equal(["$1,860.00", "$0.00", "$0.00", "$19.90", "$37.55", "$0.00", "$0.00", "$0.00", "$1,802.55"], Row(d, "Darragh O'Connor"));
        Assert.Equal(["$2,142.86", "$0.00", "$428.57", "$171.43", "$93.21", "$0.00", "$0.00", "$0.00", "$1,449.65"], Row(d, "Niamh Kelly"));
        Assert.Equal(["$3,250.00", "$0.00", "$241.30", "$51.05", "$141.40", "$0.00", "$48.75", "$0.00", "$2,767.50"], Row(d, "Siobhán Walsh"));
        Assert.Equal(["$3,136.00", "$0.00", "$218.50", "$47.63", "$121.80", "$0.00", "$47.04", "$0.00", "$2,701.03"], Row(d, "Tomás Byrne"));
        Assert.Equal(["$19,476.36", "$337.50", "$2,252.53", "$482.12", "$789.27", "$45.00", "$95.79", "$187.50", "$15,286.65"], Row(d, "Total"));

        Assert.Equal(["", "", "", "", "$1,451.21", "", "$95.79", "$112.50", ""], Row(d, "Employer contributions"));
        Assert.Equal("$20,798.36", Row(d, "Total payroll cost")[0]);
        Assert.Equal(20_798.36m, scene.Data.PayRuns.Sum(r => r.TotalCost));
        Assert.Equal("From 6 pay runs.", d.Footnote);
    }

    [Fact]
    public void Summary_ShowsWhatElseCameOffPay_WhenAnyoneHadAnOtherDeduction()
    {
        using var scene = new IeBooksScene(weeks: 0);
        var cian = scene.January.Lines.Single(l => l.EmployeeId == IeSampleCompany.CianId);
        cian.NetPay -= 12m;

        AccountingTableData d = Report(scene, AccountingReportType.PayrollSummary);

        Assert.Equal("Other", d.ColumnHeaders[^2]);
        Assert.Equal(["$3,750.00", "$0.00", "$358.33", "$72.24", "$163.13", "$45.00", "$187.50", "$12.00", "$2,911.80"], Row(d, "Cian Murphy"));
    }

    [Fact]
    public void Remittance_OwesRevenueItsFourParts_NaersaAndThePrsaProvider()
    {
        using var scene = new IeBooksScene();

        AccountingTableData d = Report(scene, AccountingReportType.PayrollRemittance);

        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        string[] labels = [.. d.Rows.Where(r => r.RowType == AccountingRowType.DataRow).Select(r => r.Label)];
        Assert.Equal(["Revenue", "Income tax", "USC", "PRSI", "Local Property Tax", "NAERSA", "Galway Bay PRSA", "Pay runs included: 6"], labels);
        Assert.Equal(["$3,568.92", "$1,451.21", "$5,020.13"], Row(d, "Revenue"));
        Assert.Equal(["$2,252.53", "$0.00", "$2,252.53"], Row(d, "Income tax"));
        Assert.Equal(["$482.12", "$0.00", "$482.12"], Row(d, "USC"));
        Assert.Equal(["$789.27", "$1,451.21", "$2,240.48"], Row(d, "PRSI"));
        Assert.Equal(["$45.00", "$0.00", "$45.00"], Row(d, "Local Property Tax"));
        Assert.All(d.Rows.Where(r => r.Label is "Income tax" or "USC" or "PRSI" or "Local Property Tax"), r => Assert.Equal(1, r.IndentLevel));
        Assert.Equal(["$95.79", "$95.79", "$191.58"], Row(d, "NAERSA"));
        Assert.Equal(["$187.50", "$112.50", "$300.00"], Row(d, "Galway Bay PRSA"));
        Assert.Equal(["$3,852.21", "$1,659.50", "$5,511.71"], Row(d, "Total to remit"));
    }

    [Fact]
    public void Remittance_PutsTwoPensionsWithOneProvider_OnOneRow()
    {
        using var scene = new IeBooksScene(weeks: 0, before: data =>
            IeSampleCompany.Employee(data, IeSampleCompany.NiamhId).Ie!.Pensions.Add(new IePension
            {
                Id = "PEN-NIAMH-PRSA",
                Type = IePensionType.Prsa,
                Provider = "Galway Bay PRSA ",
                EmployeeKind = IeAmountKind.Percent,
                EmployeeAmount = 4m,
                EmployerKind = IeAmountKind.Percent,
                EmployerAmount = 2m,
            }));

        AccountingTableData d = Report(scene, AccountingReportType.PayrollRemittance);

        decimal total = scene.January.Lines.SelectMany(l => l.Ie!.Statutory).Where(s => IeAgencies.IsPension(s.AgencyId)).Sum(s => s.Employee + s.Employer);
        Assert.Single(d.Rows, r => r.Label.StartsWith("Galway Bay PRSA", StringComparison.Ordinal));
        Assert.Equal("$" + total.ToString("N2", CultureInfo.InvariantCulture), Row(d, "Galway Bay PRSA")[2]);
    }
}
