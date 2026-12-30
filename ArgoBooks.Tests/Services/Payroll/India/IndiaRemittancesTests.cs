using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>What the sample shop owes EPFO, ESIC, the Income Tax Department and Maharashtra for December, and recording that it paid them.</summary>
public class IndiaRemittancesTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-remit-" + Guid.NewGuid().ToString("N"));
    private readonly IndiaPayrollRateService _rates;
    private readonly CompanyData _shop;

    public IndiaRemittancesTests()
    {
        _rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache));
        _shop = IndiaSampleYear.Shop(_rates);
    }

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, true);
        GC.SuppressFinalize(this);
    }

    private List<IndiaAgencyOwed> Owed() => IndiaRemittances.ForRuns(_shop, _rates.GetForDate);

    private IndiaAgencyOwed Unpaid(string agency) => Owed().Single(o => o.AgencyId == agency && !o.IsPaid);

    [Fact]
    public void DecembersCards_MatchSectionThree()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);

        List<IndiaAgencyOwed> unpaid = Owed().Where(o => !o.IsPaid).ToList();

        Assert.Equal(["epfo", "esic", "income-tax", "lwf:MH", "pt:MH"], unpaid.Select(o => o.AgencyId));
        IndiaAgencyOwed pf = unpaid[0];
        Assert.Equal(26_608m, pf.Amount);
        Assert.Equal(new DateTime(2027, 1, 15), pf.Due);
        Assert.Equal(new DateTime(2026, 12, 1), pf.PeriodStart);
        Assert.Equal(20_843m, pf.ByCode["pf"]);
        Assert.Equal(532m, pf.ByCode["pf-admin"]);
        Assert.Equal(4_701m, pf.ByCode["eps"]);
        Assert.Equal(532m, pf.ByCode["edli"]);

        IndiaAgencyOwed esi = unpaid[1];
        Assert.Equal((2_260m, 425m, 1_835m), (esi.Amount, esi.Employee, esi.Employer));
        Assert.Equal(new DateTime(2027, 1, 15), esi.Due);

        Assert.Equal((8_125m, new DateTime(2027, 1, 7)), (unpaid[2].Amount, unpaid[2].Due));

        IndiaAgencyOwed lwf = unpaid[3];
        Assert.Equal((500m, 125m, 375m), (lwf.Amount, lwf.Employee, lwf.Employer));
        Assert.Equal((new DateTime(2026, 7, 1), new DateTime(2026, 12, 31)), (lwf.PeriodStart, lwf.PeriodEnd));
        Assert.Equal("MH", lwf.State);

        IndiaAgencyOwed pt = unpaid[4];
        Assert.Equal(7_200m, pt.Amount);
        Assert.Equal(9, pt.Runs.Count);
        Assert.Equal(new DateTime(2027, 3, 15), pt.Due);
        Assert.Equal(IndiaDueTask.PayAndFile, pt.Task);
    }

    [Fact]
    public void ProfessionalTaxStillToTake_IsJanuaryAndFebruaryOnTodaysSalaries()
    {
        IndiaAgencyOwed pt = Unpaid("pt:MH");

        // Four people pay ₹200 in January, and February's last instalment is ₹300 for each.
        Assert.Equal(800m + 1_200m, IndiaRemittances.ProfessionalTaxStillToTake(_shop, pt, _rates.GetForDate));
    }

    [Fact]
    public void EachUnpaidMonth_IsItsOwnPayment_AndAsOfLeavesOutLaterRuns()
    {
        Assert.Equal(9, Owed().Count(o => o.AgencyId == "epfo"));
        Assert.Equal(8, IndiaRemittances.ForRuns(_shop, _rates.GetForDate, new DateTime(2026, 12, 30)).Count(o => o.AgencyId == "epfo"));
    }

    [Fact]
    public void RecordingAPayment_PostsTheExpense_KeepsTheChallan_AndClearsWhatIsOwed()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        IndiaAgencyOwed tds = Unpaid("income-tax");

        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(_shop, tds, new IndiaPaymentDetails(new DateTime(2027, 1, 6), null, "0510308", "00412"));

        Assert.Equal(8_125m, recorded.Expense.Total);
        Assert.Equal(new DateTime(2027, 1, 6), recorded.Expense.Date);
        Assert.Equal("BSR 0510308 · Challan 00412", recorded.Expense.ReferenceNumber);
        Assert.StartsWith("Payroll remittance - ", recorded.Expense.Description);
        Assert.Contains(recorded.Expense, _shop.Expenses);
        Assert.Equal(recorded.Expense.Id, IndiaSampleYear.DecemberRun(_shop).IndiaRemittanceExpenseIds!["income-tax"]);
        Assert.Null(recorded.Payment);
        IndiaSalaryTdsChallan challan = IndiaSalaryTdsReturns.Challan(_shop, new DateTime(2026, 12, 1))!;
        Assert.Equal(("0510308", "00412", new DateTime(2027, 1, 6)), (challan.BsrCode, challan.ChallanNumber, challan.PaidOn));
        Assert.Equal(new DateTime(2027, 1, 6), IndiaSalaryTdsReturns.RemittedOn(_shop, new DateTime(2026, 12, 1)));

        IndiaAgencyOwed paid = Owed().Single(o => o.AgencyId == "income-tax" && o.Runs.Contains(IndiaSampleYear.DecemberRun(_shop)));
        Assert.True(paid.IsPaid);
        Assert.Equal("0510308", paid.Challan!.BsrCode);
        Assert.DoesNotContain(Owed(), o => o.AgencyId == "income-tax" && !o.IsPaid);
    }

    [Fact]
    public void UndoingATdsPayment_PutsBackTheChallanTypedInBefore()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        var december = new DateTime(2026, 12, 1);
        IndiaSalaryTdsReturns.RecordChallan(_shop, new IndiaSalaryTdsChallan { Month = december, BsrCode = "0510308", ChallanNumber = "00400", Interest = 15m });

        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(_shop, Unpaid("income-tax"), new IndiaPaymentDetails(new DateTime(2027, 1, 6), null, "0510308", "00412"));
        Assert.Equal(("00412", 15m), (IndiaSalaryTdsReturns.Challan(_shop, december)!.ChallanNumber, IndiaSalaryTdsReturns.Challan(_shop, december)!.Interest));

        IndiaRemittances.Undo(_shop, recorded);
        Assert.Equal("00400", IndiaSalaryTdsReturns.Challan(_shop, december)!.ChallanNumber);

        IndiaRemittances.Redo(_shop, recorded);
        Assert.Equal("00412", IndiaSalaryTdsReturns.Challan(_shop, december)!.ChallanNumber);
    }

    [Fact]
    public void UndoTakesThePaymentBack_AndRedoPutsItBack()
    {
        IndiaAgencyOwed pf = Owed().First(o => o.AgencyId == "epfo");
        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(_shop, pf, new IndiaPaymentDetails(new DateTime(2026, 5, 12), "2051312000123"));

        IndiaRemittances.Undo(_shop, recorded);

        Assert.DoesNotContain(recorded.Expense, _shop.Expenses);
        Assert.Null(_shop.IndiaPayrollFilings);
        Assert.All(_shop.PayRuns, r => Assert.Null(r.IndiaRemittanceExpenseIds));
        Assert.Equal(9, Owed().Count(o => o.AgencyId == "epfo" && !o.IsPaid));

        IndiaRemittances.Redo(_shop, recorded);

        Assert.Contains(recorded.Expense, _shop.Expenses);
        Assert.Equal("2051312000123", Assert.Single(_shop.IndiaPayrollFilings!.Payments).Reference);
        Assert.Equal(8, Owed().Count(o => o.AgencyId == "epfo" && !o.IsPaid));
    }

    [Fact]
    public void AnUnpaidVoidedRun_AndItsReversal_OweNothing()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), _rates);

        service.Void(_shop, IndiaSampleYear.DecemberRun(_shop));

        Assert.Equal(["pt:MH"], Owed().Where(o => !o.IsPaid).Select(o => o.AgencyId));
        Assert.Equal(6_400m, Unpaid("pt:MH").Amount);
    }

    [Fact]
    public void APaidMonthThatIsVoided_KeepsItsCredit_AndTheNextMonthsAreOwedInFull()
    {
        IndiaAgencyOwed october = Owed().Single(o => o.AgencyId == "esic" && o.PeriodStart == new DateTime(2026, 10, 1));
        IndiaAgencyOwed november = Owed().Single(o => o.AgencyId == "esic" && o.PeriodStart == new DateTime(2026, 11, 1));
        IndiaRemittances.Record(_shop, october, new IndiaPaymentDetails(new DateTime(2026, 11, 10), null));

        new IndiaPayrollService(new IndiaPayrollEngine(), _rates).Void(_shop, october.Runs.Single());

        // ESIC makes each month's challan from that month's upload, so October's credit can't come off November's or December's.
        Assert.DoesNotContain(Owed(), o => o.AgencyId == "esic" && !o.IsPaid && o.PeriodStart == new DateTime(2026, 10, 1));
        IndiaAgencyOwed next = Owed().Single(o => o.AgencyId == "esic" && !o.IsPaid && o.Runs.Contains(november.Runs.Single()));
        Assert.Equal((november.Amount, new DateTime(2026, 11, 1), new DateTime(2026, 11, 30)), (next.Amount, next.PeriodStart, next.PeriodEnd));
        Assert.Equal(2_260m, Owed().Single(o => o.AgencyId == "esic" && !o.IsPaid && o.PeriodStart == IndiaSampleYear.December).Amount);
    }

    [Fact]
    public void APaidMonthDoneAgainForLess_LeavesDecembersTdsWholeOnItsOwnChallan()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        IndiaSalaryTdsReturns.RecordChallan(_shop, new IndiaSalaryTdsChallan
        {
            Month = new DateTime(2026, 11, 1), PaidOn = new DateTime(2026, 12, 6), BsrCode = "0510308", ChallanNumber = "00351",
        });
        var service = new IndiaPayrollService(new IndiaPayrollEngine(), _rates);
        PayRun november = _shop.PayRuns.Single(r => r.PeriodStart == new DateTime(2026, 11, 1));
        service.Void(_shop, november);
        PayRun again = service.CreateDraft(_shop, november.PayDate, november.PeriodStart, november.PeriodEnd)!;
        again.Lines.Single(l => l.EmployeeId == "EMP-002").India!.DaysWithoutPay = 2;
        service.Recalculate(_shop, again);
        again.Status = PayRunStatus.Approved;
        _shop.PayRuns.Add(again);

        IndiaAgencyOwed tds = Unpaid("income-tax");
        IndiaAgencyOwed pf = Unpaid("epfo");
        IndiaRemittances.Record(_shop, tds, new IndiaPaymentDetails(new DateTime(2027, 1, 6), null, "0510308", "00412"));

        Assert.Equal((8_125m, IndiaSampleYear.December), (tds.Amount, tds.PeriodStart));
        Assert.Equal([IndiaSampleYear.DecemberRun(_shop)], tds.Runs);
        Assert.Equal((26_608m, IndiaSampleYear.December), (pf.Amount, pf.PeriodStart));
        Assert.Equal("00351", IndiaSalaryTdsReturns.Challan(_shop, new DateTime(2026, 11, 1))!.ChallanNumber);
        Assert.Equal("00412", IndiaSalaryTdsReturns.Challan(_shop, IndiaSampleYear.December)!.ChallanNumber);
    }

    [Fact]
    public void AStatesCreditFromAPaidVoidedRun_StillComesOffItsNextPayment()
    {
        IndiaSampleYear.PayBeforeDecember(_shop, _rates);
        PayRun june = _shop.PayRuns.Single(r => r.PeriodStart == new DateTime(2026, 6, 1));

        new IndiaPayrollService(new IndiaPayrollEngine(), _rates).Void(_shop, june);

        // June's ₹500 of welfare fund was paid with January–June's return, and it covers July–December's ₹500.
        Assert.DoesNotContain(Owed(), o => o.AgencyId == "lwf:MH" && !o.IsPaid);
    }

    [Fact]
    public void TheBusinesssOwnProfessionalTax_IsOwedForTheYear_UntilPaid()
    {
        IndiaAgencyOwed own = Assert.Single(IndiaRemittances.OwnProfessionalTax(_shop, new DateTime(2027, 1, 2), _rates.GetForDate));
        Assert.Equal(("pt-own:MH", 2_500m, new DateTime(2027, 3, 31)), (own.AgencyId, own.Amount, own.Due));
        Assert.Equal("MH", own.State);
        Assert.Contains("PTEC", own.AgencyName);

        IndiaRemittanceRecorded recorded = IndiaRemittances.Record(_shop, own, new IndiaPaymentDetails(new DateTime(2027, 1, 20), "MH-PTEC-0042"));

        IndiaAgencyOwed paid = Assert.Single(IndiaRemittances.OwnProfessionalTax(_shop, new DateTime(2027, 1, 21), _rates.GetForDate));
        Assert.True(paid.IsPaid);
        Assert.Equal("MH-PTEC-0042", paid.Payment!.Reference);
        Assert.Empty(recorded.Runs);
        Assert.Equal(new DateTime(2027, 1, 20), IndiaRemittances.OwnTaxPayment(_shop, "MH", new DateTime(2026, 6, 1))!.PaidOn);
    }

    [Fact]
    public void LastYearsOwnProfessionalTax_IsStillOwedAfter31March_UntilPaid()
    {
        var april = new DateTime(2027, 4, 2);
        IndiaAgencyOwed own = Assert.Single(IndiaRemittances.OwnProfessionalTax(_shop, april, _rates.GetForDate));
        Assert.Equal(("pt-own:MH", new DateTime(2026, 4, 1), new DateTime(2027, 3, 31), 2_500m), (own.AgencyId, own.PeriodStart, own.Due, own.Amount));
        Assert.False(own.IsPaid);

        IndiaRemittances.Record(_shop, own, new IndiaPaymentDetails(april, "MH-PTEC-0051"));

        Assert.True(Assert.Single(IndiaRemittances.OwnProfessionalTax(_shop, april, _rates.GetForDate)).IsPaid);
    }
}
