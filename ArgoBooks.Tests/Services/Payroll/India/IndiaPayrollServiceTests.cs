using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

// The engine pieces are still to come, so a stand-in answers with the design's hand-worked December figures and these tests check everything around it.
public class IndiaPayrollServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-service-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollRateService BuiltInRates() => new(new UsCachePlatformService(_cache));

    private IndiaPayrollService Service(IndiaSampleRun.Calculator? calculator = null) =>
        new(calculator ?? new IndiaSampleRun.Calculator(), BuiltInRates());

    private static PayRun Draft(IndiaPayrollService service, CompanyData data) =>
        service.CreateDraft(data, IndiaSampleRun.PayDate, IndiaSampleRun.PeriodStart, IndiaSampleRun.PayDate)!;

    [Fact]
    public void ADecemberDraftIsOnTheIndianEditionWithIndianFiguresOnly()
    {
        PayRun run = Draft(Service(), IndiaSampleRun.Company());

        Assert.Equal("IN-2026-27", run.RateEditionId);
        Assert.Equal(PayRunStatus.Draft, run.Status);
        Assert.Equal(6, run.Lines.Count);
        Assert.All(run.Lines, l =>
        {
            Assert.NotNull(l.India);
            Assert.Null(l.Us);
            Assert.Equal(0m, l.CppEmployee + l.CppEmployer + l.EiEmployee + l.EiEmployer + l.FederalTax + l.ProvincialTax);
            Assert.Equal(0m, l.CraRemittance);
            Assert.Equal(0m, l.QuebecRemittance);
        });
    }

    [Fact]
    public void TheDecemberTotalsMatchTheHandWorkedFigures()
    {
        PayRun run = Draft(Service(), IndiaSampleRun.Company());

        Assert.Equal(2_50_505m, run.Lines.Sum(l => l.GrossPay));
        Assert.Equal(2_28_258m, run.TotalNetPay);
        Assert.Equal(16_046m, run.TotalEmployerShare);
        Assert.Equal(2_66_551m, run.Lines.Sum(l => l.TotalCost));
        Assert.Equal(38_293m, run.Lines.Sum(l => l.TotalRemittance));
        Assert.Equal(38_293m, run.Lines.Sum(l => l.IndiaRemittance));
    }

    [Fact]
    public void EachBodyIsOwedItsShare()
    {
        PayRun run = Draft(Service(), IndiaSampleRun.Company());

        Dictionary<string, decimal> owed = run.Lines
            .SelectMany(l => l.India!.Statutory)
            .GroupBy(s => s.AgencyId)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.Employee + s.Employer));

        Assert.Equal(26_608m, owed[IndiaStatutoryCodes.Epfo]);
        Assert.Equal(2_260m, owed[IndiaStatutoryCodes.Esic]);
        Assert.Equal(8_125m, owed[IndiaStatutoryCodes.IncomeTax]);
        Assert.Equal(500m, owed["lwf:MH"]);
        Assert.Equal(800m, owed["pt:MH"]);
    }

    [Theory]
    [InlineData("EMP-001", 52_000, 48_800)]
    [InlineData("EMP-002", 1_25_000, 1_13_650)]
    [InlineData("EMP-003", 19_500, 17_498)]
    [InlineData("EMP-004", 18_715, 16_909)]
    [InlineData("EMP-005", 21_290, 18_893)]
    [InlineData("EMP-006", 14_000, 12_508)]
    public void EachEmployeesLineKeepsTheEnginesGrossAndNet(string id, int gross, int net)
    {
        PayRunLine line = Draft(Service(), IndiaSampleRun.Company()).Lines.Single(l => l.EmployeeId == id);

        Assert.Equal(gross, line.GrossPay);
        Assert.Equal(net, line.NetPay);
        Assert.Equal(gross - net, line.India!.EmployeeShare);
        Assert.Equal("MH", line.Province);
    }

    [Fact]
    public void TheEngineIsGivenTheEditionThePeriodAndTheMonthlySalary()
    {
        var calculator = new IndiaSampleRun.Calculator();

        Draft(Service(calculator), IndiaSampleRun.Company());

        IndiaPayInput sneha = calculator.Inputs.Single(i => i.Employee.Id == "EMP-003");
        Assert.Equal("IN-2026-27", sneha.Rates.EditionId);
        Assert.Equal(IndiaSampleRun.PayDate, sneha.PayDate);
        Assert.Equal(IndiaSampleRun.PeriodStart, sneha.PeriodStart);
        Assert.Equal(19_500m, sneha.Line.BasePay);
        Assert.Empty(sneha.EarlierThisTaxYear);
    }

    [Fact]
    public void ApprovingRecordsEachEmployeesNetPayAndLeavesTheStatutoryAmountsOwing()
    {
        CompanyData data = IndiaSampleRun.Company();
        IndiaPayrollService service = Service();
        PayRun run = Draft(service, data);
        data.PayRuns.Add(run);

        List<Expense> wages = service.ApproveAndRecord(data, run);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Equal(6, wages.Count);
        Assert.Equal(2_28_258m, wages.Sum(e => e.Total));
        Assert.Equal(38_293m, PayrollBooks.OwingAsOf(data, IndiaSampleRun.PayDate).Sum(o => o.Amount));
    }

    [Fact]
    public void PayingEpfoLeavesTheOtherBodiesOwing()
    {
        CompanyData data = IndiaSampleRun.Company();
        IndiaPayrollService service = Service();
        PayRun run = Draft(service, data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        data.Expenses.Add(new Expense { Id = "EXP-EPFO", Date = new DateTime(2027, 1, 15) });
        run.IndiaRemittanceExpenseIds = new Dictionary<string, string> { [IndiaStatutoryCodes.Epfo] = "EXP-EPFO" };

        Assert.Equal(38_293m, PayrollBooks.OwingAsOf(data, new DateTime(2027, 1, 14)).Sum(o => o.Amount));
        Assert.Equal(11_685m, PayrollBooks.OwingAsOf(data, new DateTime(2027, 1, 15)).Sum(o => o.Amount));
        Assert.Contains("EXP-EPFO", PayrollBooks.ExpenseIds(data));
    }

    [Fact]
    public void VoidingCancelsTheRunAndWhatItOwes()
    {
        CompanyData data = IndiaSampleRun.Company();
        IndiaPayrollService service = Service();
        PayRun run = Draft(service, data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        PayRun reversal = service.Void(data, run)!;

        Assert.Equal(PayRunStatus.Void, run.Status);
        Assert.Equal(run.Id, reversal.VoidsPayRunId);
        Assert.Equal(-38_293m, reversal.Lines.Sum(l => l.IndiaRemittance));
        Assert.Equal(-16_046m, reversal.TotalEmployerShare);
        Assert.Equal(0m, PayrollBooks.OwingAsOf(data, IndiaSampleRun.PayDate).Sum(o => o.Amount));
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void NoDraftBeforeTheFirstIndianEdition()
    {
        Assert.Null(Service().CreateDraft(IndiaSampleRun.Company(), new DateTime(2026, 3, 31), new DateTime(2026, 3, 1), new DateTime(2026, 3, 31)));
    }

    [Fact]
    public void RecalculatingADraftNoEditionCoversSaysSo()
    {
        CompanyData data = IndiaSampleRun.Company();
        IndiaPayrollService service = Service();
        PayRun run = Draft(service, data);
        run.PayDate = new DateTime(2026, 3, 31);

        Assert.Throws<IndiaPayrollNotSupportedException>(() => service.Recalculate(data, run));
    }

    [Fact]
    public void ARecordedRunIsNotRecalculated()
    {
        var calculator = new IndiaSampleRun.Calculator();
        CompanyData data = IndiaSampleRun.Company();
        IndiaPayrollService service = Service(calculator);
        PayRun run = Draft(service, data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
        calculator.Inputs.Clear();

        service.Recalculate(data, run);

        Assert.Empty(calculator.Inputs);
    }

    [Fact]
    public void EarlierThisTaxYearTakesRecordedRunsFromAprilOnly()
    {
        CompanyData data = IndiaSampleRun.Company();
        data.PayRuns.Add(Recorded("PR-MAR", new DateTime(2026, 3, 31)));
        data.PayRuns.Add(Recorded("PR-APR", new DateTime(2026, 4, 30)));
        data.PayRuns.Add(Recorded("PR-NOV", new DateTime(2026, 11, 30)));
        data.PayRuns.Add(Recorded("PR-JAN", new DateTime(2027, 1, 31)));
        PayRun draftNovember = Recorded("PR-DRAFT", new DateTime(2026, 11, 30));
        draftNovember.Status = PayRunStatus.Draft;
        data.PayRuns.Add(draftNovember);
        PayRun december = IndiaSampleRun.RecordedRun("PR-DEC");

        List<PayRunLine> earlier = IndiaPayrollService.EarlierThisTaxYear(data, "EMP-003", december);

        Assert.Equal([30, 30], earlier.Select(l => (int)l.HoursWorked).ToArray());
        Assert.All(earlier, l => Assert.Equal("EMP-003", l.EmployeeId));
    }

    [Fact]
    public void ADownloadedEditionTheEngineTripsOverGivesWayToTheBuiltInCopy()
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollIndia"));
        IndiaPayrollRateTable downloaded = IndiaRateTestData.Table("IN-2026-27", revision: 2);
        File.WriteAllBytes(Path.Combine(_cache, "PayrollIndia", "2026-27.json.gz"), IndiaRateTestData.Bytes(downloaded));
        var rates = new IndiaPayrollRateService(new UsCachePlatformService(_cache), IndiaRateTestData.Embedded(IndiaRateTestData.Table("IN-2026-27", revision: 1)));
        var calculator = new IndiaSampleRun.Calculator { Fail = i => i.Rates.Revision == 2 ? new InvalidOperationException("bad figures") : null };

        PayRun run = new IndiaPayrollService(calculator, rates).CreateDraft(IndiaSampleRun.Company(), IndiaSampleRun.PayDate, IndiaSampleRun.PeriodStart, IndiaSampleRun.PayDate)!;

        Assert.Equal(2_28_258m, run.TotalNetPay);
        Assert.Equal(1, rates.GetForDate(IndiaSampleRun.PayDate)!.Revision);
    }

    private static PayRun Recorded(string id, DateTime payDate) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        Lines = [new PayRunLine { EmployeeId = "EMP-003", HoursWorked = 30 }, new PayRunLine { EmployeeId = "EMP-004", HoursWorked = 31 }],
    };
}
