using System.Globalization;
using System.Reflection;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Fynbos Bakery's December 2026 in the reports: the monthly run of 24 December and Lerato's five weekly runs, against design section 3.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class ZaPayrollReportsTests : IDisposable
{
    // Every test here only reads the company, so one build serves them all.
    private static readonly Lazy<CompanyData> Year = new(() => ZaSampleYear.Build(new DateTime(2027, 1, 4)));

    private static readonly ReportFilters December = new() { StartDate = new DateTime(2026, 12, 1), EndDate = new DateTime(2026, 12, 31) };

    private readonly PayrollReleaseScope _southAfricaOn = new(southAfrica: true, singapore: false);

    // Without a rate service the reports keep rand amounts as they are, so a rate cached by another test can't turn them into Pending.
    private readonly ExchangeRateService? _rates = SetRates(null);

    public void Dispose()
    {
        SetRates(_rates);
        _southAfricaOn.Dispose();
    }

    private static ExchangeRateService? SetRates(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    private static CompanyData Data => Year.Value;

    private static AccountingTableData Report(AccountingReportType type) => new AccountingReportDataService(Data, December).GetReportData(type);

    private static decimal? Money(string cell)
    {
        if (cell.Length == 0)
            return null;
        var value = decimal.Parse(new string(cell.Where(c => char.IsDigit(c) || c == '.').ToArray()), CultureInfo.InvariantCulture);
        return cell.StartsWith('(') || cell.Contains('-') ? -value : value;
    }

    private static decimal?[] Cells(AccountingTableData d, string label) => d.Rows.Single(r => r.Label == label).Values.Select(Money).ToArray();

    private static List<PayRun> DecemberRuns() => Data.PayRuns.Where(r => r.PayDate.Year == 2026 && r.PayDate.Month == 12).ToList();

    [Fact]
    public void DecemberHoldsTheMonthlyRunAndLeratosFiveWeeklyRuns()
    {
        List<PayRun> runs = DecemberRuns();

        Assert.Equal(6, runs.Count);
        Assert.Equal(
            [new DateTime(2026, 12, 4), new DateTime(2026, 12, 11), new DateTime(2026, 12, 18), new DateTime(2026, 12, 24), new DateTime(2026, 12, 24), new DateTime(2026, 12, 31)],
            runs.Select(r => r.PayDate).Order());
        Assert.Single(runs, r => r.Lines.Count == 5);
    }

    [Fact]
    public void PayrollSummary_HasAColumnForEachAmountTakenOffPay_AndDecembersTotals()
    {
        var d = Report(AccountingReportType.PayrollSummary);

        // Columns follow the order the report meets them: Lerato's run of 4 December, with only UIF taken off, comes first.
        Assert.Equal(["Employee", "Gross", "UIF", "PAYE", "Pension fund", "Medical aid", "Provident fund", "Net", "Employer only"], d.ColumnHeaders);
        Assert.Equal(d.ColumnHeaders.Count, d.ColumnWidthRatios.Count);
        Assert.Equal("From 6 pay runs.", d.Footnote);

        // Gross 156,432.31 plus Lerato's 6,720.00; net 114,516.92 plus her 1,267.20 x 4 and 1,584.00.
        Assert.Equal([163_152.31m, 727.88m, 27_429.71m, 4_875.00m, 6_550.00m, 1_400.00m, 121_169.72m, null], Cells(d, "Total"));
        Assert.Equal([71_000.00m, 177.12m, 16_996.33m, 4_875.00m, 3_450.00m, 0.00m, 45_501.55m, null], Cells(d, "Naledi Mokoena"));
        Assert.Equal([6_720.00m, 67.20m, 0.00m, 0.00m, 0.00m, 0.00m, 6_652.80m, null], Cells(d, "Lerato Khumalo"));
    }

    [Fact]
    public void PayrollSummary_PutsSdlAndTheEmploymentTaxIncentiveUnderEmployerOnly()
    {
        var d = Report(AccountingReportType.PayrollSummary);

        decimal eti = DecemberRuns().SelectMany(r => r.Lines).SelectMany(l => l.Za!.Statutory).Where(s => s.Code == ZaStatutoryCodes.Eti).Sum(s => s.Employer);
        Assert.Equal(-2_085.00m, eti);

        // Nothing is taken off pay for SDL or the incentive, so Employer only holds SDL 1,592.51 less the incentive's 2,085.00.
        Assert.Equal([null, 727.88m, null, 4_875.00m, 3_450.00m, 1_400.00m, null, -492.49m], Cells(d, "Employer contributions"));

        // The monthly run's 8,910.99, the weekly runs' UIF 67.20 and SDL 67.20, and the 31 December run's give-back of 915.00.
        decimal employer = Cells(d, "Total payroll cost")[0]!.Value - Cells(d, "Total")[0]!.Value;
        Assert.Equal(9_960.39m, employer);
        Assert.Equal(173_112.70m, Cells(d, "Total payroll cost")[0]);
    }

    [Fact]
    public void PayrollRemittance_HasSarsAndEachFund()
    {
        var d = Report(AccountingReportType.PayrollRemittance);

        Assert.Equal(["Agency", "Withheld", "Employer", "Total"], d.ColumnHeaders);
        Assert.Equal(
            ["Protea Medical Scheme", "Protea Umbrella Pension Fund", "Protea Umbrella Provident Fund", "SARS"],
            d.Rows.TakeWhile(r => r.RowType != AccountingRowType.SeparatorLine).Select(r => r.Label));

        // PAYE 27,429.71 and UIF 727.88 withheld; UIF 727.88 and SDL 1,592.51 less ETI 2,085.00 from the employer: the EMP201's 28,392.98.
        Assert.Equal([28_157.59m, 235.39m, 28_392.98m], Cells(d, "SARS"));
        Assert.Equal([4_875.00m, 4_875.00m, 9_750.00m], Cells(d, "Protea Umbrella Pension Fund"));
        Assert.Equal([1_400.00m, 1_400.00m, 2_800.00m], Cells(d, "Protea Umbrella Provident Fund"));
        Assert.Equal([6_550.00m, 3_450.00m, 10_000.00m], Cells(d, "Protea Medical Scheme"));
        Assert.Equal([40_982.59m, 9_960.39m, 50_942.98m], Cells(d, "Total to remit"));
        Assert.Contains(d.Rows, r => r.Label == "Pay runs included: 6");
    }

    [Fact]
    public void IncomeStatement_CountsDecembersPayOnce()
    {
        List<PayRunLine> lines = DecemberRuns().SelectMany(r => r.Lines).ToList();
        HashSet<string> wageIds = lines.Select(l => l.ExpenseId!).ToHashSet();
        var wages = Data.Expenses.Where(e => wageIds.Contains(e.Id)).ToList();

        Assert.Equal(10, wages.Count);
        Assert.All(wages, e => Assert.Equal(12, e.Date.Month));
        Assert.Equal(121_169.72m, wages.Sum(e => e.Total));

        var d = Report(AccountingReportType.IncomeStatement);

        // Pay is counted from the runs, gross plus the employer's share with the incentive taken off, so the wage expenses and November's payments to SARS and the funds add nothing.
        Assert.Equal(163_152.31m, Cells(d, "Wages and Salaries")[0]);
        Assert.Equal(9_960.39m, Cells(d, "Employer Payroll Contributions")[0]);
        Assert.Equal(173_112.70m, Cells(d, "Total Overheads")[0]);
    }

    [Fact]
    public void BalanceSheet_OwesDecembersSarsAndFundAmountsAtTheMonthEnd()
    {
        var d = Report(AccountingReportType.BalanceSheet);

        // SARS 28,392.98 and the funds 22,550.00, all due on 7 January; every earlier month was paid on the 4th.
        Assert.Equal(50_942.98m, Cells(d, "Payroll Remittances Owing")[0]);
    }
}
