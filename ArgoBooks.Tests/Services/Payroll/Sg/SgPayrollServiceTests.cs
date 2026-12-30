using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

// A stand-in calculator answers with design 3.3's December gross and net for each employee, so these tests check everything around the engine.
public class SgPayrollServiceTests : IDisposable
{
    private static readonly DateTime January = new(2027, 1, 1);
    private static readonly DateTime February = new(2027, 2, 1);
    private static readonly DateTime JanuaryPayDate = new(2027, 1, 29);
    private static readonly DateTime RizalLastDay = new(2027, 2, 26);

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-sg-service-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private SgPayrollRateService BuiltInRates() => new(new UsCachePlatformService(_cache));

    private SgPayrollService Service(SgFixedCalculator? calculator = null) => new(calculator ?? new SgFixedCalculator(), BuiltInRates());

    private static PayRun December(SgPayrollService service, CompanyData data) =>
        service.CreateDraft(data, SgSampleStaff.December, SgSampleStaff.DecemberPayDate)!;

    private static Employee Rizal(CompanyData data) => data.Employees.Single(e => e.Id == SgSampleStaff.RizalId);

    private static CompanyData RizalLeaving()
    {
        CompanyData data = SgSampleStaff.Company();
        SgSampleStaff.SetRizalLeaving(Rizal(data));
        return data;
    }

    [Fact]
    public void ADecemberDraftHasEveryoneForTheWholeMonthOnTheYearsEdition()
    {
        PayRun run = December(Service(), SgSampleStaff.Company());

        Assert.Equal(7, run.Lines.Count);
        Assert.Equal(new DateTime(2026, 12, 1), run.PeriodStart);
        Assert.Equal(new DateTime(2026, 12, 31), run.PeriodEnd);
        Assert.Equal("SG-2026", run.RateEditionId);
        Assert.Equal(PayRunStatus.Draft, run.Status);
        Assert.Equal(new DateTime(2026, 12, 31), run.PayDate);
        Assert.All(run.Lines, l =>
        {
            Assert.NotNull(l.Sg);
            Assert.Null(l.India);
            Assert.Equal(string.Empty, l.Province);
            Assert.Equal(12, l.PayPeriodsPerYear);
            Assert.Equal(0m, l.CppEmployee + l.EiEmployee + l.FederalTax + l.ProvincialTax);
        });
    }

    [Fact]
    public void EachLineKeepsTheCalculatorsGrossAndNet()
    {
        PayRun run = December(Service(), SgSampleStaff.Company());

        Assert.Equal(47_360.56m, run.TotalGross);
        Assert.Equal(39_635.56m, run.TotalNetPay);
        PayRunLine farah = run.Lines.Single(l => l.EmployeeId == SgSampleStaff.FarahId);
        Assert.Equal(18_000m, farah.GrossPay);
        Assert.Equal(15_174m, farah.NetPay);
        Assert.Equal("Farah Rahman", farah.EmployeeName);
    }

    [Theory]
    [InlineData(2026, 12, SgWorkWeek.FiveDays, SgPayDay.LastWorkingDay, "2026-12-31")]
    [InlineData(2027, 1, SgWorkWeek.FiveDays, SgPayDay.LastWorkingDay, "2027-01-29")]
    [InlineData(2027, 2, SgWorkWeek.SixDays, SgPayDay.LastWorkingDay, "2027-02-27")]
    [InlineData(2027, 1, SgWorkWeek.FiveDays, SgPayDay.LastDay, "2027-01-31")]
    public void TheDefaultPayDateFollowsThePayDaySetting(int year, int month, SgWorkWeek week, SgPayDay payDay, string expected)
    {
        var setup = new SgPayrollSetup { WorkWeek = week, RestDay = DayOfWeek.Sunday, PayDay = payDay };

        DateTime payDate = SgPayrollService.DefaultPayDate(setup, new DateTime(year, month, 1), SgSampleStaff.Rates(year));

        Assert.Equal(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), payDate);
    }

    [Fact]
    public void DecembersDefaultPayDateIsThursdayTheThirtyFirst()
    {
        DateTime payDate = SgPayrollService.DefaultPayDate(SgSampleStaff.Setup(), SgSampleStaff.December, SgSampleStaff.Rates(2026));

        Assert.Equal(new DateTime(2026, 12, 31), payDate);
        Assert.Equal(DayOfWeek.Thursday, payDate.DayOfWeek);
    }

    [Fact]
    public void TheCalculatorIsGivenTheWageMonthItsEditionAndTheSetup()
    {
        var calculator = new SgFixedCalculator();

        December(Service(calculator), SgSampleStaff.Company());

        SgPayInput farah = calculator.Inputs.Single(i => i.Employee.Id == SgSampleStaff.FarahId);
        Assert.Equal(SgSampleStaff.December, farah.WageMonth);
        Assert.Equal(SgSampleStaff.DecemberPayDate, farah.PayDate);
        Assert.Equal("SG-2026", farah.Rates.EditionId);
        Assert.Equal("201912345K", farah.Setup.Uen);
        Assert.Empty(farah.EarlierThisYear);
        Assert.Empty(farah.EarlierThisWageMonth);
        Assert.Empty(Assert.Single(calculator.Settled));
    }

    [Fact]
    public void NoDraftForAMonthNoEditionCovers()
    {
        Assert.Null(Service().CreateDraft(SgSampleStaff.Company(), new DateTime(2025, 12, 1), new DateTime(2025, 12, 31)));
    }

    [Fact]
    public void RecalculatingADraftNoEditionCoversSaysSo()
    {
        CompanyData data = SgSampleStaff.Company();
        SgPayrollService service = Service();
        PayRun run = December(service, data);
        run.PeriodStart = new DateTime(2025, 12, 1);
        run.PeriodEnd = new DateTime(2025, 12, 31);

        Assert.Throws<SgPayrollNotSupportedException>(() => service.Recalculate(data, run));
    }

    [Fact]
    public void ApprovingRecordsSevenExpensesAtTheNetPays()
    {
        CompanyData data = SgSampleStaff.Company();
        SgPayrollService service = Service();
        PayRun run = December(service, data);
        data.PayRuns.Add(run);

        List<Expense> wages = service.ApproveAndRecord(data, run);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        Assert.Equal(7, wages.Count);
        Assert.Equal(39_635.56m, wages.Sum(e => e.Total));
        Assert.Contains(wages, e => e.Description == "Wages - Nurul Huda binte Ismail" && e.Total == 5_218m);
        Assert.Equal(run.TotalRemittance, PayrollBooks.OwingAsOf(data, SgSampleStaff.DecemberPayDate).Sum(o => o.Amount));
        Assert.All(data.Employees, e => Assert.False(e.IsArchived));
    }

    [Fact]
    public void ASecondDecemberDraftIsAnotherRunForTheMonth()
    {
        CompanyData data = SgSampleStaff.Company();
        var calculator = new SgFixedCalculator();
        SgPayrollService service = Service(calculator);
        Assert.False(SgPayrollService.IsSecondRun(data, SgSampleStaff.December));

        PayRun first = December(service, data);
        data.PayRuns.Add(first);
        service.ApproveAndRecord(data, first);
        calculator.Inputs.Clear();
        calculator.Settled.Clear();

        PayRun second = December(service, data);

        Assert.True(SgPayrollService.IsSecondRun(data, new DateTime(2026, 12, 15)));
        Assert.False(SgPayrollService.IsSecondRun(data, SgSampleStaff.November));
        Assert.False(SgPayrollService.IsSecondRun(data, January));
        Assert.Equal(7, second.Lines.Count);
        Assert.NotEqual(first.Id, second.Id);
        SgPayInput tan = calculator.Inputs.Single(i => i.Employee.Id == SgSampleStaff.TanId);
        Assert.Equal(first.Lines.Single(l => l.EmployeeId == SgSampleStaff.TanId), Assert.Single(tan.EarlierThisWageMonth));
        Assert.Empty(tan.EarlierThisYear);
        Assert.Equal(7, calculator.Settled.Single().Count);
        Assert.Equal(0m, second.Lines.Single(l => l.EmployeeId == SgSampleStaff.DanielId).Sg!.Hours);
    }

    [Fact]
    public void VoidingMakesAReversalThatCancelsTheRun()
    {
        CompanyData data = SgSampleStaff.Company();
        SgPayrollService service = Service();
        PayRun run = December(service, data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        PayRun reversal = service.Void(data, run)!;

        Assert.Equal(PayRunStatus.Void, run.Status);
        Assert.Equal(run.Id, reversal.VoidsPayRunId);
        Assert.Equal(-run.TotalRemittance, reversal.TotalRemittance);
        Assert.Equal(-run.TotalNetPay, reversal.TotalNetPay);
        Assert.Equal(0m, run.Lines.Concat(reversal.Lines).Sum(l => l.Sg!.TotalStatutory));
        Assert.Equal(0m, run.Lines.Concat(reversal.Lines).Sum(l => l.Sg!.Ow + l.Sg.Aw + l.Sg.CpfTotal + l.Sg.Earnings.Sum(e => e.Amount)));
        Assert.Equal(0m, PayrollBooks.OwingAsOf(data, SgSampleStaff.DecemberPayDate).Sum(o => o.Amount));
        Assert.Empty(data.Expenses);
        Assert.False(SgPayrollService.IsSecondRun(data, SgSampleStaff.December));
        Assert.Empty(SgPayrollService.EarlierThisWageMonth(data, December(service, data)));
    }

    [Fact]
    public void EarlierThisYearTakesTheRunsThatStandForEarlierMonthsOfTheYear()
    {
        CompanyData data = SgSampleStaff.Company();
        data.PayRuns.Add(Recorded("PR-2025", new DateTime(2025, 11, 1), 1m));
        data.PayRuns.Add(Recorded("PR-OCT", SgSampleStaff.October, 2m, PayRunStatus.Void));
        data.PayRuns.Add(Recorded("PR-OCT-REV", SgSampleStaff.October, -2m, voids: "PR-OCT"));
        data.PayRuns.Add(Recorded("PR-NOV", SgSampleStaff.November, 3m));
        data.PayRuns.Add(Recorded("PR-SEP-DRAFT", new DateTime(2026, 9, 1), 4m, PayRunStatus.Draft));
        data.PayRuns.Add(Recorded("PR-DEC", SgSampleStaff.December, 5m));
        data.PayRuns.Add(Recorded("PR-JAN", January, 6m));
        PayRun december = Recorded("PR-DEC-2", SgSampleStaff.December, 0m, PayRunStatus.Draft);

        List<PayRunLine> earlierThisYear = SgPayrollService.EarlierThisYear(data, SgSampleStaff.FarahId, december);
        List<PayRunLine> earlierThisMonth = SgPayrollService.EarlierThisWageMonth(data, december);

        Assert.Equal([3m], earlierThisYear.Select(l => l.GrossPay).ToArray());
        Assert.Equal([5m, 5m], earlierThisMonth.Select(l => l.GrossPay).ToArray());
    }

    [Fact]
    public void RizalsPayIsHeldFromTheJanuaryPayDateOnceHeHasGivenNotice()
    {
        CompanyData data = RizalLeaving();
        var calculator = new SgFixedCalculator();
        SgPayrollService service = Service(calculator);

        service.CreateDraft(data, January, JanuaryPayDate);
        Assert.True(calculator.HeldFor(SgSampleStaff.RizalId));
        Assert.False(calculator.HeldFor(SgSampleStaff.FarahId));

        calculator.Inputs.Clear();
        December(service, data);
        Assert.False(calculator.HeldFor(SgSampleStaff.RizalId));
    }

    [Fact]
    public void RizalsFinalRunPaysHimAloneOnHisLastDayAndArchivesHimOnceApproved()
    {
        CompanyData data = RizalLeaving();
        Employee rizal = Rizal(data);
        rizal.EndDate = null;
        var calculator = new SgFixedCalculator();
        SgPayrollService service = Service(calculator);

        PayRun final = service.CreateFinalRun(data, rizal, RizalLastDay)!;

        PayRunLine line = Assert.Single(final.Lines);
        Assert.Equal(SgSampleStaff.RizalId, line.EmployeeId);
        Assert.Equal(RizalLastDay, final.PayDate);
        Assert.Equal(February, final.PeriodStart);
        Assert.Equal(new DateTime(2027, 2, 28), final.PeriodEnd);
        Assert.Equal("SG-2027", final.RateEditionId);
        Assert.Equal(PayRunStatus.Draft, final.Status);
        Assert.Equal(3m, Assert.Single(calculator.Inputs).Line.Sg!.LeaveNotTakenDays);
        Assert.True(calculator.HeldFor(SgSampleStaff.RizalId));
        Assert.False(rizal.IsArchived);

        data.PayRuns.Add(final);
        service.ApproveAndRecord(data, final);

        Assert.True(rizal.IsArchived);
        Assert.Equal(RizalLastDay, rizal.EndDate);
        Assert.Same(final, SgPayrollService.FinalRun(data, rizal));
        Assert.Null(service.CreateFinalRun(data, rizal, RizalLastDay));

        service.Void(data, final);
        Assert.Null(SgPayrollService.FinalRun(data, rizal));
        Assert.NotNull(service.CreateFinalRun(data, rizal, RizalLastDay));
    }

    [Fact]
    public void AFinalRunNeedsALeaving()
    {
        CompanyData data = SgSampleStaff.Company();

        Assert.Null(Service().CreateFinalRun(data, Rizal(data), RizalLastDay));
    }

    [Fact]
    public void ADismissedEmployeesFinalRunPaysNoLeave()
    {
        CompanyData data = RizalLeaving();
        Rizal(data).Sg!.Leaving!.Reason = SgLeavingReason.Dismissed;
        var calculator = new SgFixedCalculator();

        Service(calculator).CreateFinalRun(data, Rizal(data), new DateTime(2027, 3, 3));

        Assert.Equal(0m, Assert.Single(calculator.Inputs).Line.Sg!.LeaveNotTakenDays);
    }

    [Fact]
    public void ApprovingTheWholeCompanysRunInTheLeavingMonthArchivesNobody()
    {
        CompanyData data = RizalLeaving();
        SgPayrollService service = Service();
        PayRun february = service.CreateDraft(data, February, RizalLastDay)!;
        data.PayRuns.Add(february);

        service.ApproveAndRecord(data, february);

        Assert.Equal(7, february.Lines.Count);
        Assert.All(data.Employees, e => Assert.False(e.IsArchived));
        Assert.Null(SgPayrollService.FinalRun(data, Rizal(data)));
    }

    [Fact]
    public void ADraftLeavesOutWhoeverIsntEmployedInTheMonth()
    {
        CompanyData data = SgSampleStaff.Company();
        data.Employees.Single(e => e.Id == SgSampleStaff.ChenId).StartDate = new DateTime(2027, 1, 4);
        data.Employees.Single(e => e.Id == SgSampleStaff.TanId).EndDate = new DateTime(2026, 11, 30);
        data.Employees.Single(e => e.Id == SgSampleStaff.NurulId).IsArchived = true;

        PayRun run = December(Service(), data);

        Assert.Equal([SgSampleStaff.FarahId, SgSampleStaff.ArjunId, SgSampleStaff.DanielId, SgSampleStaff.RizalId], run.Lines.Select(l => l.EmployeeId).ToArray());
    }

    [Fact]
    public void SomeoneArchivedByAnEarlyFinalRunIsStillPaidForTheMonthsBeforeIt()
    {
        CompanyData data = RizalLeaving();
        SgPayrollService service = Service();
        PayRun final = service.CreateFinalRun(data, Rizal(data), RizalLastDay)!;
        data.PayRuns.Add(final);
        service.ApproveAndRecord(data, final);

        Assert.Contains(service.CreateDraft(data, January, JanuaryPayDate)!.Lines, l => l.EmployeeId == SgSampleStaff.RizalId);
        Assert.DoesNotContain(service.CreateDraft(data, February, RizalLastDay)!.Lines, l => l.EmployeeId == SgSampleStaff.RizalId);
        Assert.DoesNotContain(service.CreateDraft(data, new DateTime(2027, 3, 1), new DateTime(2027, 3, 31))!.Lines, l => l.EmployeeId == SgSampleStaff.RizalId);
    }

    [Fact]
    public void ARecordedRunIsNotRecalculated()
    {
        var calculator = new SgFixedCalculator();
        CompanyData data = SgSampleStaff.Company();
        SgPayrollService service = Service(calculator);
        PayRun run = December(service, data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
        calculator.Inputs.Clear();

        service.Recalculate(data, run);

        Assert.Empty(calculator.Inputs);
    }

    [Fact]
    public void TheCalculatorsNotesAreKeptForTheReview()
    {
        SgPayrollService service = Service();

        December(service, SgSampleStaff.Company());

        Assert.Equal(7, service.Notes.Count(n => n.Kind == SgNoteKind.PrYear));
    }

    [Fact]
    public void AnEmployeeTheCalculatorCantPayIsNamed()
    {
        var calculator = new SgFixedCalculator { Fail = i => i.Employee.Id == SgSampleStaff.ChenId ? new SgPayrollNotSupportedException("the pay item 'x' is no longer in payroll setup") : null };

        var ex = Assert.Throws<SgPayrollNotSupportedException>(() => December(Service(calculator), SgSampleStaff.Company()));

        Assert.Equal("Chen Mei Ling (the pay item 'x' is no longer in payroll setup)", ex.Message);
    }

    [Fact]
    public void ADownloadedEditionTheCalculatorTripsOverGivesWayToTheBuiltInCopy()
    {
        Directory.CreateDirectory(Path.Combine(_cache, "PayrollSg"));
        File.WriteAllBytes(Path.Combine(_cache, "PayrollSg", "2026.json.gz"), SgRateTestData.Bytes(SgRateTestData.Table("SG-2026", revision: 2)));
        SgPayrollRateService rates = SgRateTestData.Service(_cache, null, SgRateTestData.Table("SG-2026", revision: 1));
        var calculator = new SgFixedCalculator { Fail = i => i.Rates.Revision == 2 ? new InvalidOperationException("bad figures") : null };

        PayRun run = new SgPayrollService(calculator, rates).CreateDraft(SgSampleStaff.Company(), SgSampleStaff.December, SgSampleStaff.DecemberPayDate)!;

        Assert.Equal(39_635.56m, run.TotalNetPay);
        Assert.Equal(1, rates.GetForDate(SgSampleStaff.December)!.Revision);
    }

    private static PayRun Recorded(string id, DateTime month, decimal gross, PayRunStatus status = PayRunStatus.Approved, string? voids = null) => new()
    {
        Id = id,
        PayDate = month.AddMonths(1).AddDays(-1),
        PeriodStart = month,
        PeriodEnd = month.AddMonths(1).AddDays(-1),
        Status = status,
        VoidsPayRunId = voids,
        Lines =
        [
            new PayRunLine { EmployeeId = SgSampleStaff.FarahId, GrossPay = gross, Sg = new SgPayLine { WageMonth = month } },
            new PayRunLine { EmployeeId = SgSampleStaff.TanId, GrossPay = gross, Sg = new SgPayLine { WageMonth = month } },
        ],
    };
}

/// <summary>Answers every employee with their design 3.3 December gross and net, CPF Board owed the difference plus 100 from the employer, and a PR year note for each.</summary>
internal sealed class SgFixedCalculator : ISgPayrollCalculator
{
    private static readonly Dictionary<string, (decimal Gross, decimal Net)> December = new()
    {
        [SgSampleStaff.FarahId] = (18_000m, 15_174m),
        [SgSampleStaff.TanId] = (10_400m, 8_317m),
        [SgSampleStaff.NurulId] = (6_550m, 5_218m),
        [SgSampleStaff.ArjunId] = (4_988.90m, 4_356.90m),
        [SgSampleStaff.ChenId] = (4_000m, 3_398.50m),
        [SgSampleStaff.DanielId] = (1_200m, 956m),
        [SgSampleStaff.RizalId] = (2_221.66m, 2_215.16m),
    };

    public List<SgPayInput> Inputs { get; } = [];

    /// <summary>Whether each input's line was marked held when it was worked out, by employee.</summary>
    public Dictionary<string, bool> Held { get; } = [];

    public List<IReadOnlyList<PayRunLine>> Settled { get; } = [];

    public Func<SgPayInput, Exception?>? Fail { get; init; }

    public bool HeldFor(string employeeId) => Held[employeeId];

    public SgPayResult Calculate(SgPayInput input)
    {
        Inputs.Add(input);
        SgPayLine entered = input.Line.Sg!;
        Held[input.Employee.Id] = entered.HeldForTaxClearance;
        if (Fail?.Invoke(input) is { } failure)
            throw failure;

        (decimal gross, decimal net) = December[input.Employee.Id];
        var sg = new SgPayLine
        {
            WageMonth = input.WageMonth,
            Hours = entered.Hours,
            LeaveNotTakenDays = entered.LeaveNotTakenDays,
            HeldForTaxClearance = entered.HeldForTaxClearance,
            Earnings = [new SgEarning { ItemId = "basic", Name = "Basic salary", Cpf = SgCpfWage.Ordinary, Amount = gross }],
            Ow = gross,
            CpfTotal = gross - net + 100m,
            CpfEmployee = gross - net,
            Statutory =
            [
                new PayrollStatutoryLine
                {
                    Code = SgStatutoryCodes.Cpf, Name = "CPF", AgencyId = SgAgencies.Cpf, AgencyName = SgAgencies.Name(SgAgencies.Cpf),
                    Employee = gross - net, Employer = 100m, Wages = gross,
                },
            ],
        };
        return new SgPayResult(gross, net, sg, [new SgNote(SgNoteKind.PrYear, input.Employee.Id, false)]);
    }

    public void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, SgPayrollRateTable rates) => Settled.Add(earlierThisWageMonth);
}
