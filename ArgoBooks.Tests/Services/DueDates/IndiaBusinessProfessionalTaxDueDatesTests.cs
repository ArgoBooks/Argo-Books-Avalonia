using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The Professional Tax the business pays on its own account each year, from the built-in rates and payroll setup's answers.</summary>
public class IndiaBusinessProfessionalTaxDueDatesTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-own-pt-" + Guid.NewGuid().ToString("N"));
    private readonly CompanyData _shop = IndiaSampleStaff.Company();

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, true);
        GC.SuppressFinalize(this);
    }

    private IndiaStateLevySetup Levies => _shop.Settings.Company.IndiaPayroll!.StateLevies;

    private List<DueDateItem> Items(DateTime today, DateTime until) =>
        new IndiaBusinessProfessionalTaxDueDates(new IndiaPayrollRateService(new UsCachePlatformService(_cache)))
            .DueDates(new DueDateQuery(_shop, today, until)).ToList();

    private void MoveStaffTo(string state, int count = int.MaxValue)
    {
        foreach (var employee in _shop.Employees)
            employee.Province = state;
        foreach (var employee in _shop.Employees.Skip(count))
            employee.IsArchived = true;
    }

    [Fact]
    public void TheShopsPtec_IsDueOn31March_For2500()
    {
        var item = Assert.Single(Items(new DateTime(2027, 1, 15), new DateTime(2027, 3, 31)));

        Assert.Equal("payroll:pt-own:MH:2026-27", item.Id);
        Assert.Equal(new DateTime(2027, 3, 31), item.Date);
        Assert.Equal(DueDateKind.Payroll, item.Kind);
        Assert.Equal(DueDateTask.Pay, item.Task);
        Assert.Equal(2_500m, item.Amount);
        Assert.Equal("Professional Tax on your business, {0} ({1})", item.What.English);
        Assert.Equal("Maharashtra", Assert.IsType<DueText>(item.What.Args[0]).English);
        Assert.Equal("PTEC", item.What.Args[1]);
        Assert.Equal("2026-27", Assert.Single(item.For.Args));
        Assert.True(item.IsReady);
        Assert.Equal(IndiaPayrollDueDates.Opens, item.Opens);
        Assert.Null(item.DoneOn);
    }

    [Fact]
    public void NextYearsTax_WaitsForNextYearsRates()
    {
        Assert.Equal(["payroll:pt-own:MH:2026-27"], Items(new DateTime(2027, 3, 20), new DateTime(2027, 6, 30)).Select(i => i.Id));
    }

    [Fact]
    public void AKarnatakaShop_PaysByItsStaff_Before30April()
    {
        MoveStaffTo("KA");
        Levies.BusinessKind = IndiaBusinessKind.ShopOrEstablishment;

        var item = Assert.Single(Items(new DateTime(2026, 4, 10), new DateTime(2026, 6, 30)));
        Assert.Equal("payroll:pt-own:KA:2026-27", item.Id);
        Assert.Equal(new DateTime(2026, 4, 29), item.Date);
        Assert.Equal(2_500m, item.Amount);

        MoveStaffTo("KA", 5);
        Assert.Empty(Items(new DateTime(2026, 4, 10), new DateTime(2026, 6, 30)));
    }

    [Fact]
    public void AnUnansweredKind_CountsAsTheMostItCouldBe()
    {
        MoveStaffTo("KA", 2);

        Assert.Equal(2_500m, Assert.Single(Items(new DateTime(2026, 4, 10), new DateTime(2026, 6, 30))).Amount);
    }

    [Fact]
    public void MadhyaPradesh_ChargesOnlyAboveTwentyLakhOfTurnover()
    {
        MoveStaffTo("MP");
        var today = new DateTime(2026, 4, 10);
        var until = new DateTime(2026, 9, 30);

        Levies.Turnover = 15_00_000m;
        Assert.Empty(Items(today, until));

        Levies.Turnover = 25_00_000m;
        var item = Assert.Single(Items(today, until));
        Assert.Equal(new DateTime(2026, 9, 29), item.Date);
        Assert.Equal(2_500m, item.Amount);
    }

    [Fact]
    public void APassedDate_StaysUntilThePaymentIsRecorded()
    {
        MoveStaffTo("KA");
        var today = new DateTime(2026, 5, 10);
        Assert.Null(Assert.Single(Items(today, new DateTime(2027, 3, 31))).DoneOn);

        _shop.Expenses.Add(new Expense { Id = "EXP-1", Date = new DateTime(2026, 4, 27), Total = 2_500m });
        _shop.IndiaPayrollFilings = new IndiaPayrollFilingRecords();
        _shop.IndiaPayrollFilings.Payments.Add(new IndiaStatutoryPayment
        {
            Id = "own-pt",
            AgencyId = "pt-own:KA",
            PeriodStart = new DateTime(2026, 4, 1),
            PeriodEnd = new DateTime(2027, 3, 31),
            PaidOn = new DateTime(2026, 4, 27),
            Amount = 2_500m,
            ExpenseId = "EXP-1",
        });

        var item = Assert.Single(Items(today, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2026, 4, 27), item.DoneOn);
        Assert.DoesNotContain(DueDatesService.Shared.Between(_shop, today, new DateTime(2027, 3, 31)), r => r.Id == item.Id);
    }

    [Fact]
    public void LastYearsUnpaidTax_StaysAfterTheYearEnds_ForACompanyThatRanPayrollThen()
    {
        var today = new DateTime(2027, 4, 10);
        Assert.Empty(Items(today, new DateTime(2027, 6, 30)));

        _shop.PayRuns.Add(new PayRun
        {
            Id = "PR-2026-12", Status = PayRunStatus.Approved, PeriodStart = new DateTime(2026, 12, 1), PeriodEnd = new DateTime(2026, 12, 31),
            PayDate = new DateTime(2026, 12, 31), Lines = [new PayRunLine { EmployeeId = "EMP-002", India = new IndiaPayLine() }],
        });

        var item = Assert.Single(Items(today, new DateTime(2027, 6, 30)));
        Assert.Equal(("payroll:pt-own:MH:2026-27", new DateTime(2027, 3, 31), 2_500m), (item.Id, item.Date, item.Amount));
        Assert.Null(item.DoneOn);
        Assert.Contains(DueDatesService.Shared.Between(_shop, today, new DateTime(2027, 6, 30)), r => r.Id == item.Id);
    }

    [Fact]
    public void ProfessionalTaxTurnedOffInSetup_LeavesItOut()
    {
        Levies.ProfessionalTaxOff.Add("MH");

        Assert.Empty(Items(new DateTime(2027, 1, 15), new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void BeforeAnyoneIsAdded_TheCompanysOwnStateCounts_OncePayrollIsSetUp()
    {
        _shop.Employees.Clear();
        _shop.Settings.Company.ProvinceState = "Maharashtra";

        Assert.Single(Items(new DateTime(2027, 1, 15), new DateTime(2027, 3, 31)));

        _shop.Settings.Company.IndiaPayroll = null;
        Assert.Empty(Items(new DateTime(2027, 1, 15), new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void OutsideIndia_NothingIsDue()
    {
        _shop.Settings.Company.Country = "Canada";

        Assert.Empty(Items(new DateTime(2027, 1, 15), new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void TheDueDatesListTakesItsDates()
    {
        Assert.Contains(DueDatesService.Shared.Providers, p => p is IndiaBusinessProfessionalTaxDueDates);
    }
}
