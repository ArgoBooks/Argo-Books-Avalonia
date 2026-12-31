using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.DueDates;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The one list of due dates, checked against the India design's S23 sample on 15 January 2027.</summary>
public class DueDatesServiceTests
{
    private static readonly DateTime Today = S23DueDates.Today;

    private static IReadOnlyList<DueDateRow> Next60Days(DueDateKind? kind = null) =>
        S23DueDates.Service().Between(new CompanyData(), Today, Today.AddDays(60), kind);

    [Fact]
    public void S23_ListsTheNext60Days_InDateOrder_WithTheLargestAmountFirstWithinADay()
    {
        var rows = Next60Days();

        Assert.Equal(
        [
            (new DateTime(2027, 1, 15), "PF (EPFO): upload ECR and pay", (decimal?)26_608m, DueDateStatus.DueToday),
            (new DateTime(2027, 1, 15), "ESI (ESIC): upload contributions and pay", 2_260m, DueDateStatus.DueToday),
            (new DateTime(2027, 1, 15), "Labour Welfare Fund, Maharashtra", 500m, DueDateStatus.Done),
            (new DateTime(2027, 1, 18), "Final pay for {0}", 20_407m, DueDateStatus.Due),
            (new DateTime(2027, 1, 20), "GSTR-3B and GST payment", 1_27_742m, DueDateStatus.Due),
            (new DateTime(2027, 1, 31), "Form 138 (was 24Q): TDS on salaries", null, DueDateStatus.Ready),
            (new DateTime(2027, 1, 31), "Form 140 (was 26Q): TDS on supplier payments", null, DueDateStatus.Ready),
            (new DateTime(2027, 1, 31), "Labour Welfare Fund return (Form A-1)", null, DueDateStatus.Open),
            (new DateTime(2027, 2, 7), "TDS deposit: salaries and supplier payments", null, DueDateStatus.Open),
            (new DateTime(2027, 2, 11), "GSTR-1", null, DueDateStatus.Open),
            (new DateTime(2027, 2, 20), "GSTR-3B and GST payment", null, DueDateStatus.Open),
            (new DateTime(2027, 3, 15), "Advance tax: the whole year", 1_12_320m, DueDateStatus.Open),
            (new DateTime(2027, 3, 15), "Professional Tax return (Form III)", 9_500m, DueDateStatus.Open),
        ], rows.Select(r => (r.Date, r.What.English, r.Amount, r.Status)));
    }

    [Fact]
    public void S23_LeavesOutWhatWasDoneBeforeToday()
    {
        var ids = Next60Days().Select(r => r.Id).ToList();

        Assert.DoesNotContain("gst:gstr1:2026-12", ids);
        Assert.DoesNotContain("payroll:tds:2026-12", ids);
    }

    [Fact]
    public void S23_PaidLabourWelfareFund_KeepsTheDayItWasPaid()
    {
        var lwf = Next60Days().Single(r => r.Id == "payroll:lwf:MH:2026-H2");

        Assert.Equal(new DateTime(2027, 1, 12), lwf.DoneOn);
        Assert.Equal(DueDateTask.Pay, lwf.Task);
    }

    [Fact]
    public void S23_SalaryAndSupplierTds_ShareOneDepositRow()
    {
        var deposit = Next60Days().Single(r => r.Date == new DateTime(2027, 2, 7));

        Assert.Equal("tds-deposit:2027-01", deposit.Id);
        Assert.Equal(["payroll:tds:2027-01", "tds:deposit:2027-01"], deposit.Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData(DueDateKind.Gst, new[] { "GSTR-3B and GST payment", "GSTR-1", "GSTR-3B and GST payment" })]
    [InlineData(DueDateKind.Tds, new[] { "Form 140 (was 26Q): TDS on supplier payments", "TDS deposit: supplier payments" })]
    [InlineData(DueDateKind.IncomeTax, new[] { "Advance tax: the whole year" })]
    public void S23_FilteredByKind_ShowsOnlyThatKind_AndASharedRowByItsOwnPart(DueDateKind kind, string[] what)
    {
        Assert.Equal(what, Next60Days(kind).Select(r => r.What.English));
    }

    [Fact]
    public void S23_Payroll_HasTheSalaryPartOfTheTdsDeposit()
    {
        var rows = Next60Days(DueDateKind.Payroll);

        Assert.Equal(8, rows.Count);
        Assert.Contains(rows, r => r.What.English == "TDS deposit: salaries" && r.Date == new DateTime(2027, 2, 7));
    }

    [Fact]
    public void S23_Next30Days_EndsWithJanuarysGstr1On11February()
    {
        var rows = S23DueDates.Service().Between(new CompanyData(), Today, Today.AddDays(30));

        Assert.Equal(new DateTime(2027, 2, 11), rows[^1].Date);
        Assert.Equal(10, rows.Count);
    }

    [Fact]
    public void S23_RemindersOn15January_AreWhatIsDueWithinThreeDays_AndStillToDo()
    {
        var rows = S23DueDates.Service().Reminders(new CompanyData(), Today);

        Assert.Equal(["PF (EPFO): upload ECR and pay", "ESI (ESIC): upload contributions and pay", "Final pay for {0}"], rows.Select(r => r.What.English));
    }

    [Fact]
    public void AnUndoneDateBeforeToday_IsListedFirstAsOverdue()
    {
        var service = new DueDatesService(new S23DueDates.Provider("late",
            S23DueDates.Item("late", new DateTime(2026, 12, 20), DueDateKind.Gst, new("GSTR-3B and GST payment"), new("November"), 1_18_430m, DueDateTask.File)));
        service.Register(S23DueDates.IncomeTax());

        var rows = service.Between(new CompanyData(), Today, Today.AddDays(60));

        Assert.Equal(DueDateStatus.Overdue, rows[0].Status);
        Assert.Equal(new DateTime(2026, 12, 20), rows[0].Date);
        Assert.Contains(service.Reminders(new CompanyData(), Today), r => r.Id == "late");
    }

    [Theory]
    [InlineData(7, false, DueDateStatus.Due)]
    [InlineData(8, false, DueDateStatus.Open)]
    [InlineData(8, true, DueDateStatus.Ready)]
    [InlineData(1, true, DueDateStatus.Due)]
    [InlineData(0, false, DueDateStatus.DueToday)]
    [InlineData(-1, true, DueDateStatus.Overdue)]
    public void Status_IsDueWithinAWeek_AndOpenOrReadyAfter(int daysAway, bool ready, DueDateStatus status)
    {
        Assert.Equal(status, DueDatesService.StatusOn(Today.AddDays(daysAway), null, ready, Today));
    }

    [Fact]
    public void Status_IsDoneOncePaid_EvenWhenLate()
    {
        Assert.Equal(DueDateStatus.Done, DueDatesService.StatusOn(Today.AddDays(-3), Today.AddDays(-1), false, Today));
    }

    [Fact]
    public void SharedRow_AddsUpItsAmounts_OnlyWhenEveryPartKnowsItsOwn()
    {
        var shared = new SharedDueRow("tds-deposit:2027-02", new("TDS deposit: salaries and supplier payments"));
        DueDateItem Part(string id, decimal? amount) =>
            S23DueDates.Item(id, new DateTime(2027, 2, 7), DueDateKind.Tds, new("TDS deposit"), new("January"), amount, shared: shared);

        var known = new DueDatesService(new S23DueDates.Provider("a", Part("a", 8_125m)), new S23DueDates.Provider("b", Part("b", 630m)));
        var unknown = new DueDatesService(new S23DueDates.Provider("a", Part("a", 8_125m)), new S23DueDates.Provider("b", Part("b", null)));

        Assert.Equal(8_755m, known.Between(new CompanyData(), Today, Today.AddDays(60)).Single().Amount);
        Assert.Null(unknown.Between(new CompanyData(), Today, Today.AddDays(60)).Single().Amount);
    }

    [Fact]
    public void Register_ReplacesTheProviderWithTheSameId()
    {
        var service = new DueDatesService(S23DueDates.Gst());

        service.Register(new S23DueDates.Provider("gst"));

        Assert.Single(service.Providers);
        Assert.Empty(service.Between(new CompanyData(), Today, Today.AddDays(60)));
    }

    [Fact]
    public void Shared_HasIndianSouthAfricanSingaporeAndIrishPayroll_EachUnderItsOwnId()
    {
        var ids = DueDatesService.Shared.Providers.Select(p => p.Id).ToList();

        Assert.Contains("payroll", ids);
        Assert.Contains("payroll-za", ids);
        Assert.Contains("payroll-sg", ids);
        Assert.Contains("payroll-ie", ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void AnExtendedDate_KeepsTheDateTheRulesGave()
    {
        var service = new DueDatesService(new S23DueDates.Provider("gst",
            S23DueDates.Item("gst:gstr3b:2027-01", new DateTime(2027, 2, 27), DueDateKind.Gst, new("GSTR-3B and GST payment"), new("January"),
                extendedFrom: new DateTime(2027, 2, 20))));

        var row = service.Between(new CompanyData(), Today, Today.AddDays(60)).Single();

        Assert.Equal(new DateTime(2027, 2, 20), row.ExtendedFrom);
        Assert.Equal(new DateTime(2027, 2, 27), row.Date);
    }

    [Theory]
    [InlineData(2027, 1, 15, "2026-27", 2027, 3, 31)]
    [InlineData(2027, 4, 1, "2027-28", 2028, 3, 31)]
    [InlineData(2026, 3, 31, "2025-26", 2026, 3, 31)]
    public void FinancialYear_RunsAprilToMarch(int y, int m, int d, string name, int endY, int endM, int endD)
    {
        var date = new DateTime(y, m, d);

        Assert.Equal(name, IndiaFinancialYear.NameOf(date));
        Assert.Equal(new DateTime(endY, endM, endD), IndiaFinancialYear.EndOf(date));
    }
}
