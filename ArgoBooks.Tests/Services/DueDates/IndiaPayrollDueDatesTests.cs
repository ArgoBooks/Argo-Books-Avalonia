using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Services.Tds;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The sample shop's payroll dues in the Due dates list: December's payments, the year's Professional Tax, and the returns.</summary>
public class IndiaPayrollDueDatesTests : IDisposable
{
    private static readonly DateTime Today = new(2027, 1, 2);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-payroll-dues-" + Guid.NewGuid().ToString("N"));
    private readonly IndiaPayrollRateService _rates;
    private readonly CompanyData _shop;

    public IndiaPayrollDueDatesTests()
    {
        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _shop = IndiaSampleYear.Shop(_rates);
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
    }

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, true);
        GC.SuppressFinalize(this);
    }

    private List<DueDateItem> Items(DateTime until) =>
        new IndiaPayrollDueDates(_rates).DueDates(new DueDateQuery(_shop, Today, until)).ToList();

    private DueDateItem Item(string id) => Items(new DateTime(2027, 3, 31)).Single(i => i.Id == id);

    [Fact]
    public void DecembersPayments_AreDueBy15January()
    {
        DueDateItem pf = Item("payroll:epfo:2026-12");
        Assert.Equal((new DateTime(2027, 1, 15), 26_608m, DueDateTask.Pay), (pf.Date, pf.Amount, pf.Task));
        Assert.Equal("PF (EPFO): upload ECR and pay", pf.What.English);
        Assert.Equal("{0} pay", pf.For.English);
        Assert.Equal(IndiaPayrollDueDates.Opens, pf.Opens);
        Assert.True(pf.IsReady);
        Assert.Null(pf.DoneOn);

        Assert.Equal((new DateTime(2027, 1, 15), 2_260m), (Item("payroll:esic:2026-12").Date, Item("payroll:esic:2026-12").Amount));

        DueDateItem lwf = Item("payroll:lwf:MH:2026-12");
        Assert.Equal((new DateTime(2027, 1, 14), 500m), (lwf.Date, lwf.Amount));
        Assert.Equal("Labour Welfare Fund, {0}", lwf.What.English);
        Assert.Equal("{0}–{1}", lwf.For.English);
    }

    [Fact]
    public void SalaryTds_SharesTheMonthsDepositRowWithSupplierTds()
    {
        DueDateItem tds = Item("payroll:income-tax:2026-12");

        Assert.Equal((new DateTime(2027, 1, 7), 8_125m), (tds.Date, tds.Amount));
        Assert.Equal("tds-deposit:2026-12", tds.SharedRow!.Key);
    }

    [Fact]
    public void TheSharedTdsRow_IsDoneOnlyOnceSalaryAndSupplierTdsArePaid()
    {
        _shop.Expenses.Add(new Expense
        {
            Id = "PUR-001",
            Date = new DateTime(2026, 12, 18),
            SupplierId = "SUP-006",
            Total = 1m,
            Tds = new SupplierTdsDeduction { Payment = TdsPayment.ContractWork, SectionCode = "1023", Rows = [new SupplierTdsRow { Base = 45_000m, Rate = 1m, Tds = 450m }] },
        });
        var list = new DueDatesService(new SupplierTdsDueDates(), new IndiaPayrollDueDates(_rates));
        DueDateRow Row() => list.Between(_shop, Today, new DateTime(2027, 1, 31)).Single(r => r.Id == "tds-deposit:2026-12");

        Assert.Equal(8_575m, Row().Amount);

        IndiaAgencyOwed salary = IndiaRemittances.ForRuns(_shop, _rates.GetForDate).Single(o => o.AgencyId == "income-tax" && !o.IsPaid);
        IndiaRemittances.Record(_shop, salary, new IndiaPaymentDetails(new DateTime(2027, 1, 2), null, "0510308", "00412"));
        Assert.Null(Row().DoneOn);

        SupplierTdsBook.AddDeposit(_shop, new SupplierTdsDeposit { Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 2), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00413" });
        Assert.Equal(DueDateStatus.Done, Row().Status);
    }

    [Fact]
    public void ProfessionalTax_IsDueWithTheYearlyReturn_WithWhatIsStillToBeTaken()
    {
        DueDateItem pt = Item("payroll:pt:MH:2027-02");

        Assert.Equal(new DateTime(2027, 3, 15), pt.Date);
        Assert.Equal(7_200m + 2_000m, pt.Amount);
        Assert.Equal("Professional Tax, {0}", pt.What.English);
        Assert.False(pt.IsReady);
    }

    [Fact]
    public void APaidMonth_IsDone()
    {
        DueDateItem november = Items(new DateTime(2027, 3, 31)).Single(i => i.Id.StartsWith("payroll:epfo:2026-11:", StringComparison.Ordinal));

        Assert.Equal(new DateTime(2026, 12, 14), november.DoneOn);
        Assert.DoesNotContain(DueDatesService.Shared.Between(_shop, Today, new DateTime(2027, 3, 31)), r => r.Id == november.Id);
    }

    [Fact]
    public void Form138_IsDueEachQuarter_UntilMarkedFiled()
    {
        DueDateItem q3 = Item("payroll:form138:2026-Q3");
        Assert.Equal((new DateTime(2027, 1, 31), DueDateTask.File), (q3.Date, q3.Task));
        Assert.Equal("Form 138 (was 24Q): TDS on salaries", q3.What.English);
        Assert.Equal(IndiaPayrollDueDates.FilingsOpens, q3.Opens);
        Assert.Null(Item("payroll:form138:2026-Q1").DoneOn);

        IndiaSalaryTdsReturns.MarkFiled(_shop, 2026, TdsQuarter.Q1, new DateTime(2026, 7, 28), "482915630741206");

        Assert.Equal(new DateTime(2026, 7, 28), Item("payroll:form138:2026-Q1").DoneOn);
    }

    [Fact]
    public void TheWelfareFundsHalfYearReturn_IsListedToFile()
    {
        DueDateItem a1 = Assert.Single(Items(new DateTime(2027, 3, 31)), i => i.Id.StartsWith("payroll:return:", StringComparison.Ordinal) && i.Id.EndsWith("2026-12", StringComparison.Ordinal)
                                                                         && i.What.English.StartsWith("Labour Welfare Fund return", StringComparison.Ordinal));

        Assert.Equal(DueDateTask.File, a1.Task);
        Assert.True(a1.Date > new DateTime(2027, 1, 15));
        Assert.Null(a1.DoneOn);
    }

    [Fact]
    public void TheSharedListTakesPayrollDates()
    {
        Assert.Contains(DueDatesService.Shared.Providers, p => p is IndiaPayrollDueDates);
    }
}
