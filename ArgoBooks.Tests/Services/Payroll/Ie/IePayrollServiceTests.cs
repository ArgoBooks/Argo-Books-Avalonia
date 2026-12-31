using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Ie.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

// A stand-in calculator answers each employee with a fixed gross and net, so these tests check everything around the engine.
public class IePayrollServiceTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-ie-service-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IePayrollRateService BuiltInRates() => new(new UsCachePlatformService(_cache));

    private IePayrollService Service(IeFixedCalculator? calculator = null) => new(calculator ?? new IeFixedCalculator(), BuiltInRates());

    [Fact]
    public void AWeeklyDraftHoldsTheWeeklyStaffForTheWeekEndingOnTheNormalPayDay()
    {
        CompanyData data = IeSampleCompany.Company();

        PayRun run = Service().CreateDraft(data, PayFrequency.Weekly, new DateTime(2027, 1, 28))!;

        Assert.Equal(new[] { IeSampleCompany.SiobhanId, IeSampleCompany.DarraghId, IeSampleCompany.TomasId }, run.Lines.Select(l => l.EmployeeId));
        Assert.Equal((new DateTime(2027, 1, 23), new DateTime(2027, 1, 29), new DateTime(2027, 1, 28)), (run.PeriodStart, run.PeriodEnd, run.PayDate));
        Assert.Equal("IE-2027", run.RateEditionId);
        Assert.Equal(PayRunStatus.Draft, run.Status);
        Assert.All(run.Lines, l => Assert.Equal(52, l.PayPeriodsPerYear));
        Assert.Equal(1_918m, run.TotalGross);
        Assert.True(run.Lines.Single(l => l.EmployeeId == IeSampleCompany.TomasId).Ie!.IsFinal);
        Assert.Equal(3m, run.Lines.Single(l => l.EmployeeId == IeSampleCompany.TomasId).Ie!.UntakenLeaveDays);
    }

    [Fact]
    public void AMonthlyDraftCoversTheCalendarMonthAndLeavesOutWhoeverStartsLater()
    {
        CompanyData data = IeSampleCompany.Company();
        IeSampleCompany.Employee(data, IeSampleCompany.NiamhId).StartDate = new DateTime(2027, 2, 1);

        PayRun run = Service().CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;

        Assert.Equal((new DateTime(2027, 1, 1), new DateTime(2027, 1, 31)), (run.PeriodStart, run.PeriodEnd));
        Assert.Equal(new[] { IeSampleCompany.AoifeId, IeSampleCompany.CianId }, run.Lines.Select(l => l.EmployeeId));
        Assert.All(run.Lines, l => Assert.Equal(12, l.PayPeriodsPerYear));
    }

    [Fact]
    public void TheCalculatorIsGivenThePeriodTheEditionTheSetupTheRpnTheAepnAndTheYearSoFar()
    {
        CompanyData data = IeSampleCompany.Company();
        var calculator = new IeFixedCalculator();
        IePayrollService service = Service(calculator);
        IeSampleCompany.Approve(service, data, service.CreateDraft(data, PayFrequency.Weekly, new DateTime(2027, 1, 22))!);
        calculator.Inputs.Clear();
        calculator.Settled.Clear();

        service.CreateDraft(data, PayFrequency.Weekly, IeSampleCompany.January29);

        IePayInput siobhan = calculator.Inputs.Single(i => i.Employee.Id == IeSampleCompany.SiobhanId);
        Assert.Equal((PayFrequency.Weekly, 5, IeSampleCompany.January29, "IE-2027"), (siobhan.Frequency, siobhan.PeriodNumber, siobhan.PayDate, siobhan.Rates.EditionId));
        Assert.Equal("1234567FA", siobhan.Setup.EmployerRegistrationNumber);
        Assert.Equal("2", siobhan.Rpn!.RpnNumber);
        Assert.Equal("AE1000003", siobhan.Aepn!.AepnNumber);
        Assert.Single(siobhan.EarlierThisYear);
        Assert.Equal(new DateTime(2027, 1, 22), Assert.Single(siobhan.EarlierLines).PayDate);
        Assert.False(siobhan.PayDayChanged);
        Assert.Null(calculator.Inputs.Single(i => i.Employee.Id == IeSampleCompany.DarraghId).Aepn);
        Assert.Single(calculator.Settled);
    }

    [Fact]
    public void EachLineKeepsTheCalculatorsFiguresAndNotesWithTheRunsOwnAfter()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();

        PayRun run = service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;

        Assert.Equal(11_230.36m, run.TotalGross);
        Assert.Equal(8_015.57m, run.TotalNetPay);
        Assert.Equal(new[] { IeSampleCompany.AoifeId, IeSampleCompany.CianId, IeSampleCompany.NiamhId, string.Empty },
            service.Notes.Select(n => n.EmployeeId));
        Assert.Equal(IeNoteKind.SendByPayDate, service.Notes[^1].Kind);
    }

    [Fact]
    public void NoDraftForAPayDateNoEditionCovers()
    {
        Assert.Null(Service().CreateDraft(IeSampleCompany.Company(), PayFrequency.Weekly, new DateTime(2031, 1, 3)));
    }

    [Fact]
    public void RecalculatingADraftNoEditionCoversSaysSo()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        PayRun run = service.CreateDraft(data, PayFrequency.Weekly, IeSampleCompany.January29)!;
        run.PayDate = new DateTime(2031, 1, 3);

        var ex = Assert.Throws<IePayrollNotSupportedException>(() => service.Recalculate(data, run));

        Assert.Contains("2031", ex.Message);
    }

    [Fact]
    public void SemiMonthlyPayIsRefused()
    {
        Assert.Throws<IePayrollNotSupportedException>(() => Service().CreateDraft(IeSampleCompany.Company(), PayFrequency.SemiMonthly, IeSampleCompany.January29));
    }

    [Fact]
    public void AnEmployeeTheCalculatorCantPayIsNamed()
    {
        var calculator = new IeFixedCalculator { Fail = i => i.Employee.Id == IeSampleCompany.CianId ? new IePayrollNotSupportedException("the pension 'x' has no provider.") : null };

        var ex = Assert.Throws<IePayrollNotSupportedException>(() => Service(calculator).CreateDraft(IeSampleCompany.Company(), PayFrequency.Monthly, IeSampleCompany.January29));

        Assert.Equal("Cian Murphy (the pension 'x' has no provider)", ex.Message);
    }

    [Fact]
    public void ADownloadedEditionTheCalculatorTripsOverGivesWayToTheBuiltInCopy()
    {
        Directory.CreateDirectory(Path.Combine(_cache, IePayrollRateService.CacheFolderName));
        File.WriteAllBytes(Path.Combine(_cache, IePayrollRateService.CacheFolderName, "2027.json.gz"), IeRateTestData.Bytes(IeRateTestData.Table("IE-2027", revision: 2)));
        IePayrollRateService rates = IeRateTestData.Service(_cache, null, IeRateTestData.Table("IE-2027", revision: 1));
        var calculator = new IeFixedCalculator { Fail = i => i.Rates.Revision == 2 ? new InvalidOperationException("bad figures") : null };

        PayRun run = new IePayrollService(calculator, rates).CreateDraft(IeSampleCompany.Company(), PayFrequency.Monthly, IeSampleCompany.January29)!;

        Assert.Equal(8_015.57m, run.TotalNetPay);
        Assert.Equal(1, rates.GetForDate(IeSampleCompany.January29)!.Revision);
    }

    [Fact]
    public void ARecordedRunIsNotRecalculated()
    {
        CompanyData data = IeSampleCompany.Company();
        var calculator = new IeFixedCalculator();
        IePayrollService service = Service(calculator);
        PayRun run = IeSampleCompany.Approve(service, data, service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!);
        calculator.Inputs.Clear();

        service.Recalculate(data, run);

        Assert.Empty(calculator.Inputs);
    }

    [Fact]
    public void ApprovingRecordsAWageExpensePerEmployeeAtTheirNetPay()
    {
        CompanyData data = IeSampleCompany.Company();
        IePayrollService service = Service();
        PayRun run = service.CreateDraft(data, PayFrequency.Monthly, IeSampleCompany.January29)!;
        data.PayRuns.Add(run);

        var expenses = service.ApproveAndRecord(data, run);

        Assert.Equal(3, expenses.Count);
        Assert.Equal(8_015.57m, expenses.Sum(e => e.Total));
        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Empty(service.ApproveAndRecord(data, run));
    }

    [Fact]
    public void EarlierThisYearTakesTheStandingRunsOfTheTaxYearSinceTheEmploymentStarted()
    {
        CompanyData data = IeSampleCompany.Company();
        data.PayRuns.Add(Recorded("PR-2026", new DateTime(2026, 12, 25), 2026));
        data.PayRuns.Add(Recorded("PR-W1", new DateTime(2027, 1, 1), 2027));
        data.PayRuns.Add(Recorded("PR-W2", new DateTime(2027, 1, 8), 2027, PayRunStatus.Void));
        data.PayRuns.Add(Recorded("PR-W2R", new DateTime(2027, 1, 8), 2027, voids: "PR-W2"));
        data.PayRuns.Add(Recorded("PR-W3", new DateTime(2027, 1, 15), 2027));
        data.PayRuns.Add(Recorded("PR-W6", new DateTime(2027, 2, 5), 2027));
        var run = new PayRun { Id = "PR-W5", PayDate = IeSampleCompany.January29, Lines = [new PayRunLine { EmployeeId = IeSampleCompany.SiobhanId, Ie = new IePayLine { Frequency = PayFrequency.Weekly } }] };

        List<PayRunLine> earlier = IePayrollService.EarlierThisYear(data, IeSampleCompany.SiobhanId, run);

        Assert.Equal(new[] { 1, 3 }, earlier.Select(l => l.Ie!.PeriodNumber));

        IeSampleCompany.Employee(data, IeSampleCompany.SiobhanId).StartDate = new DateTime(2027, 1, 11);
        Assert.Equal(new[] { 3 }, IePayrollService.EarlierThisYear(data, IeSampleCompany.SiobhanId, run).Select(l => l.Ie!.PeriodNumber));
    }

    [Fact]
    public void TheRpnForATaxYearIsTheCurrentOneOrTheOneBeforeIt()
    {
        var ie = new IeEmployee { Rpn = new IeRpn { RpnNumber = "2", TaxYear = 2027 }, PreviousRpn = new IeRpn { RpnNumber = "1", TaxYear = 2026 } };

        Assert.Equal("2", IePayrollService.RpnFor(ie, 2027)!.RpnNumber);
        Assert.Equal("1", IePayrollService.RpnFor(ie, 2026)!.RpnNumber);
        Assert.Equal("2", IePayrollService.RpnFor(ie, 2028)!.RpnNumber);
        Assert.Null(IePayrollService.RpnFor(new IeEmployee(), 2027));
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, 5, 1, "WEEKLY-2027-W05")]
    [InlineData(PayFrequency.Biweekly, 3, 1, "FORTNIGHTLY-2027-F03")]
    [InlineData(PayFrequency.FourWeekly, 2, 1, "FOURWEEKLY-2027-P02")]
    [InlineData(PayFrequency.Monthly, 1, 1, "MONTHLY-2027-M01")]
    [InlineData(PayFrequency.Weekly, 53, 2, "WEEKLY-2027-W53-R2")]
    public void RunReferencesFollowRevenuesPattern(PayFrequency frequency, int period, int sequence, string expected)
    {
        Assert.Equal(expected, IePayrollService.RunReference(frequency, 2027, period, sequence));
    }

    [Fact]
    public void ALineItemIdUsesTheEmployerReferenceWithoutAPpsn()
    {
        Assert.Equal("MONTHLY-2027-M01-8-1", IePayrollService.LineItemId("MONTHLY-2027-M01", new IeEmployee { Ppsn = "0000009R", EmploymentId = "8", EmployerReference = "ARGO-3" }));
        Assert.Equal("MONTHLY-2027-M01-ARGO-3-2", IePayrollService.LineItemId("MONTHLY-2027-M01", new IeEmployee { EmploymentId = "8", EmployerReference = "ARGO-3" }, 2));
    }

    [Fact]
    public void AFortnightlyPeriodIsTheFourteenDaysToTheNormalPayDay()
    {
        CompanyData data = IeSampleCompany.Company();
        data.Settings.Company.IePayroll!.PayDays.Add(new IePayDays { Frequency = PayFrequency.Biweekly, On = true, Weekday = DayOfWeek.Friday, FirstPayDate = new DateTime(2027, 1, 8) });

        Assert.Equal((new DateTime(2027, 1, 9), new DateTime(2027, 1, 22)), IePayrollService.PeriodOf(data, PayFrequency.Biweekly, new DateTime(2027, 1, 21)));
    }

    private static PayRun Recorded(string id, DateTime payDate, int taxYear, PayRunStatus status = PayRunStatus.Approved, string? voids = null) => new()
    {
        Id = id,
        PayDate = payDate,
        PeriodStart = payDate.AddDays(-6),
        PeriodEnd = payDate,
        Status = status,
        VoidsPayRunId = voids,
        Lines =
        [
            new PayRunLine
            {
                EmployeeId = IeSampleCompany.SiobhanId,
                Ie = new IePayLine { Frequency = PayFrequency.Weekly, TaxYear = taxYear, PeriodNumber = IePeriods.PeriodNumber(PayFrequency.Weekly, payDate) },
            },
        ],
    };
}

/// <summary>Answers every employee with their design 3.2 week 5 or 3.3 January gross and net, and a refund note for each.</summary>
internal sealed class IeFixedCalculator : IIePayrollCalculator
{
    private static readonly Dictionary<string, (decimal Gross, decimal Net)> Figures = new()
    {
        [IeSampleCompany.AoifeId] = (5_337.50m, 3_642.12m),
        [IeSampleCompany.CianId] = (3_750m, 2_923.80m),
        [IeSampleCompany.NiamhId] = (2_142.86m, 1_449.65m),
        [IeSampleCompany.SiobhanId] = (650m, 553.50m),
        [IeSampleCompany.DarraghId] = (372m, 360.51m),
        [IeSampleCompany.TomasId] = (896m, 744.05m),
    };

    public List<IePayInput> Inputs { get; } = [];

    public List<PayRun> Settled { get; } = [];

    public Func<IePayInput, Exception?>? Fail { get; init; }

    public IePayResult Calculate(IePayInput input)
    {
        Inputs.Add(input);
        if (Fail?.Invoke(input) is { } failure)
            throw failure;

        (decimal gross, decimal net) = Figures[input.Employee.Id];
        IePayLine entered = input.Line.Ie!;
        var line = new IePayLine
        {
            Frequency = input.Frequency,
            TaxYear = 2027,
            PeriodNumber = input.PeriodNumber,
            IsFinal = entered.IsFinal,
            UntakenLeaveDays = entered.UntakenLeaveDays,
            DaysPaid = entered.DaysPaid,
            GrossPay = gross,
            NetPay = net,
        };
        return new IePayResult(gross, net, line, [new IeNote(IeNoteKind.TaxRefund, input.Employee.Id, Blocks: false, Amount: 1m)]);
    }

    public void SettleRun(PayRun run, IePayrollRateTable rates) => Settled.Add(run);
}
