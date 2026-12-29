using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using Xunit;
using static ArgoBooks.Tests.Services.India.GstReturnListTests;

namespace ArgoBooks.Tests.Services.India;

/// <summary>The GST Returns page and the GST due dates around a registration's start, a switch between monthly and quarterly returns, and PMT-06 on the portal's fixed sum.</summary>
[Collection("ExchangeRateSingleton")]
public class GstReturnScheduleEdgeTests
{
    private static readonly DateTime Year = new(2026, 4, 1);

    private static IReadOnlyList<GstReturnEntry> List(CompanyData data, DateTime today, DateTime? year = null) =>
        GstReturnList.For(data, Reg(data), year ?? Year, today, Rules, new GstReturnBooks());

    private static GstReturnEntry Entry(IReadOnlyList<GstReturnEntry> list, string returnId, int month, int year = 2026) =>
        list.Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == new DateTime(year, month, 1));

    private static void File(CompanyData data, GstReturnEntry entry, DateTime filedOn)
    {
        var (filed, payment) = GstFilings.Record(data, entry.Registration, entry.Return, entry.Figures, new GstFilingDetails(filedOn, "AA2712260012345"), rules: Rules);
        GstFilings.Add(data, filed, payment);
    }

    private static IReadOnlyList<DueDateRow> DueDates(CompanyData data, DateTime today) =>
        new DueDatesService(new GstDueDates(Rules, new GstReturnBooks())).Between(data, today, today.AddDays(60));

    private static GstFiledReturn Gstr3bFiled(DateTime start, DateTime end, decimal cash) => new()
    {
        Id = "GST-" + start.ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture), ReturnId = "gstr-3b", Name = "GSTR-3B",
        RegistrationId = "in", PeriodStart = start, PeriodEnd = end, FiledOn = end.AddDays(20), Amount = cash,
        Lines = [new GstFiledLine { Key = "paid.cash", Label = "Paid in cash", Amount = cash }]
    };

    [Fact(DisplayName = "GSTN QRMP advisory: on the fixed sum, PMT-06 is 35% of the cash the last quarter's GSTR-3B paid")]
    public void Pmt06_FixedSum_IsAShareOfTheLastQuartersCash()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Sale(data, new DateTime(2026, 11, 5), 50_000m);
        data.GstFiledReturns = [Gstr3bFiled(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), 40_000m)];

        var list = List(data, Today);

        Assert.Equal(14_000m, Entry(list, "pmt-06", 10).Figures.Amount);
        Assert.Equal(14_000m, Entry(list, "pmt-06", 11).Figures.Amount);
    }

    [Fact(DisplayName = "GSTN QRMP advisory: after a monthly GSTR-3B, the fixed sum is all the cash that month paid")]
    public void Pmt06_FixedSum_AfterAMonthlyReturn_IsAllOfItsCash()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        data.GstFiledReturns = [Gstr3bFiled(new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), 10_000m)];

        Assert.Equal(10_000m, Entry(List(data, Today), "pmt-06", 10).Figures.Amount);
    }

    [Fact]
    public void Pmt06_SelfAssessed_IsTheMonthsOwnTax()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Reg(data).India = new GstRegistrationDetails { PaysSelfAssessed = true };
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        data.GstFiledReturns = [Gstr3bFiled(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), 40_000m)];

        Assert.Equal(18_000m, Entry(List(data, Today), "pmt-06", 10).Figures.Amount);
    }

    [Fact(DisplayName = "GSTN QRMP advisory: no payment is needed in a month whose credit covers its tax, even on the fixed sum")]
    public void Pmt06_FixedSum_NothingToPayWhenCreditCoversTheMonth()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 10_000m);
        Purchase(data, new DateTime(2026, 10, 6), 20_000m, "IN:cgst-sgst-18");
        data.GstFiledReturns = [Gstr3bFiled(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), 40_000m)];

        var pmt06 = Entry(List(data, Today), "pmt-06", 10);

        Assert.Equal((GstReturnStatus.Nil, 0m), (pmt06.Status, pmt06.Figures.Amount!.Value));
    }

    [Fact]
    public void Pmt06_LinesAddUpToTheCashToPay()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 1_00_000m);
        Purchase(data, new DateTime(2026, 10, 6), 20_000m, "IN:cgst-sgst-18");

        var figures = Entry(List(data, Today), "pmt-06", 10).Figures;
        decimal Sum(string prefix) => figures.Lines.Where(l => l.Key.StartsWith(prefix, StringComparison.Ordinal)).Sum(l => l.Amount);

        Assert.Equal(14_400m, figures.Amount);
        Assert.Equal(18_000m, Sum("sales."));
        Assert.Equal(figures.Amount, Sum("sales.") + Sum("reverse.") - Sum("paid.credit"));
    }

    [Fact]
    public void ReturnsStartFromTheRegistrationDate_NotTheFirstRecord()
    {
        var data = Shop();
        Reg(data).India = new GstRegistrationDetails { RegisteredFrom = new DateTime(2026, 11, 16) };
        Sale(data, new DateTime(2026, 6, 3), 10_000m);
        Sale(data, new DateTime(2026, 11, 20), 10_000m);

        var list = List(data, Today);

        Assert.DoesNotContain(list, e => e.Return.PeriodStart < new DateTime(2026, 11, 1));
        Assert.Contains(list, e => e.Return.Rule.Id == "gstr-3b" && e.Return.PeriodStart == new DateTime(2026, 11, 1));
        Assert.DoesNotContain(DueDates(data, Today), r => r.Status == DueDateStatus.Overdue && r.Date < new DateTime(2026, 12, 1));
        Assert.DoesNotContain(GstReturnList.StillToFile(data, Reg(data), Today, Rules, new GstReturnBooks()),
            e => e.Return.PeriodStart < new DateTime(2026, 11, 1));
    }

    [Fact(DisplayName = "QRMP: after a switch to quarterly, the months filed monthly are not asked for again as a quarter")]
    public void SwitchToQuarterly_MonthsFiledMonthlyAreNotAskedForAgain()
    {
        var data = Shop();
        foreach (var month in new[] { 4, 5, 6 })
            Sale(data, new DateTime(2026, month, 5), 1_00_000m);
        var monthly = List(data, new DateTime(2026, 7, 25));
        foreach (var month in new[] { 4, 5, 6 })
        {
            File(data, Entry(monthly, "gstr-1", month), new DateTime(2026, month + 1, 10));
            File(data, Entry(monthly, "gstr-3b", month), new DateTime(2026, month + 1, 19));
        }

        Reg(data).Frequency = SalesTaxFrequency.Quarterly;
        Sale(data, new DateTime(2026, 8, 5), 1_00_000m);
        var today = new DateTime(2026, 11, 15);
        var list = List(data, today);

        var firstQuarter = list.Where(e => e.Return.PeriodStart < new DateTime(2026, 7, 1) && !e.IsAnnual).ToList();
        Assert.Equal(6, firstQuarter.Count);
        Assert.All(firstQuarter, e => Assert.True(e.IsFiled));
        Assert.All(firstQuarter, e => Assert.Equal(SalesTaxFrequency.Monthly, e.Return.Rule.Due.Frequency));
        Assert.Contains(list, e => e.Return.Rule.Id == "gstr-3b" && e.Return.PeriodStart == new DateTime(2026, 7, 1) && e.Return.PeriodEnd == new DateTime(2026, 9, 30));
        Assert.DoesNotContain(DueDates(data, today), r => r.Date < new DateTime(2026, 8, 1));
    }

    [Fact(DisplayName = "QRMP: after a switch to monthly, a quarter filed quarterly is not asked for again month by month, and keeps its quarter")]
    public void SwitchToMonthly_AQuarterFiledQuarterlyIsNotAskedForAgain()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 5, 5), 1_00_000m);
        var quarterly = List(data, new DateTime(2026, 7, 25));
        File(data, Entry(quarterly, "gstr-1", 4), new DateTime(2026, 7, 12));
        File(data, Entry(quarterly, "gstr-3b", 4), new DateTime(2026, 7, 21));

        Reg(data).Frequency = SalesTaxFrequency.Monthly;
        var today = new DateTime(2026, 8, 25);
        var list = List(data, today);

        var firstQuarter = list.Where(e => e.Return.PeriodStart < new DateTime(2026, 7, 1) && !e.IsAnnual && !e.IsStatement).ToList();
        Assert.Equal(["gstr-1", "gstr-3b"], firstQuarter.Select(e => e.Return.Rule.Id).Order());
        Assert.All(firstQuarter, e => Assert.True(e.IsFiled));
        Assert.All(firstQuarter, e => Assert.Equal((SalesTaxFrequency.Quarterly, new DateTime(2026, 6, 30)), (e.Return.Rule.Due.Frequency, e.Return.PeriodEnd)));
        Assert.DoesNotContain(list, e => e.Return.PeriodStart < new DateTime(2026, 7, 1) && e.Status == GstReturnStatus.Overdue);
        Assert.DoesNotContain(DueDates(data, today), r => r.Date < new DateTime(2026, 8, 1));
    }

    [Fact(DisplayName = "A PMT-06 month with nothing to pay is never the next filing due")]
    public void StillToFile_LeavesOutPaymentsWithNothingToPay()
    {
        var data = Shop(SalesTaxFrequency.Quarterly);
        Sale(data, new DateTime(2026, 10, 5), 10_000m);
        Purchase(data, new DateTime(2026, 10, 6), 20_000m, "IN:cgst-sgst-18");
        Sale(data, new DateTime(2026, 12, 5), 50_000m);

        var toFile = GstReturnList.StillToFile(data, Reg(data), Today, Rules, new GstReturnBooks());

        Assert.DoesNotContain(toFile, e => e.Return.Rule.Id == "pmt-06" && e.Return.PeriodEnd < Today);
        Assert.Equal("gstr-1", toFile[0].Return.Rule.Id);
    }
}
