using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The Singapore pay engine on the sample bakery's October and December 2026 (design 3.2 and 3.3), MOM's payslip, CPF's AW Example 9 and the other engine cases of design 10.1, with the editions built into the app.</summary>
public class SgPayrollEngineTests
{
    private static readonly SgPayrollEngine Engine = new();

    /// <summary>One employee's expected month: gross, wages, CPF table and amounts, fund, SDL before rounding and net.</summary>
    private sealed record Expected(
        decimal Gross, decimal Ow, decimal OwSubject, decimal Aw, decimal AwSubject, string? Table, string? Band,
        decimal Cpf, decimal CpfEmployee, decimal CpfEmployer, string Fund, decimal FundAmount, decimal Mendaki, string FundAgency, decimal Sdl, decimal Net);

    // Design 3.2: October and November are the same.
    private static readonly Dictionary<string, Expected> NormalMonth = new()
    {
        [FarahId] = new(9_000m, 9_000m, 8_000m, 0m, 0m, "1", "55 and below", 2_960m, 1_600m, 1_360m, "mbmf", 24.00m, 8.00m, "cpf", 11.25m, 7_376.00m),
        [TanId] = new(5_200m, 5_200m, 5_200m, 0m, 0m, "1", "55 and below", 1_924m, 1_040m, 884m, "cdac", 2.00m, 0m, "cpf", 11.25m, 4_158.00m),
        [NurulId] = new(3_350m, 3_350m, 3_350m, 0m, 0m, "1", "55 and below", 1_240m, 670m, 570m, "mbmf", 15.00m, 4.00m, "cpf", 8.38m, 2_665.00m),
        [ArjunId] = new(2_400m, 2_400m, 2_400m, 0m, 0m, "1", "Above 55 to 60", 816m, 432m, 384m, "sinda", 5.00m, 0m, "cpf", 6.00m, 1_963.00m),
        [ChenId] = new(4_000m, 4_000m, 4_000m, 0m, 0m, "3", "55 and below", 960m, 600m, 360m, "cdac", 1.50m, 0m, "cpf", 10.00m, 3_398.50m),
        [DanielId] = new(1_200m, 1_200m, 1_200m, 0m, 0m, "1", "55 and below", 444m, 240m, 204m, "ecf", 4.00m, 0m, "cpf", 3.00m, 956.00m),
        [RizalId] = new(1_800m, 1_800m, 0m, 0m, 0m, null, null, 0m, 0m, 0m, "mbmf", 4.50m, 1.50m, "muis", 4.50m, 1_795.50m),
    };

    // Design 3.3.
    private static readonly Dictionary<string, Expected> DecemberMonth = new()
    {
        [FarahId] = new(18_000m, 9_000m, 8_000m, 9_000m, 6_000m, "1", "55 and below", 5_180m, 2_800m, 2_380m, "mbmf", 26.00m, 8.50m, "cpf", 11.25m, 15_174.00m),
        [TanId] = new(10_400m, 5_200m, 5_200m, 5_200m, 5_200m, "1", "55 and below", 3_848m, 2_080m, 1_768m, "cdac", 3.00m, 0m, "cpf", 11.25m, 8_317.00m),
        [NurulId] = new(6_550m, 3_350m, 3_350m, 3_200m, 3_200m, "1", "55 and below", 2_424m, 1_310m, 1_114m, "mbmf", 22.00m, 7.50m, "cpf", 11.25m, 5_218.00m),
        [ArjunId] = new(4_988.90m, 2_588.90m, 2_588.90m, 2_400m, 2_400m, "1", "Above 60 to 65", 1_247m, 623m, 624m, "sinda", 9.00m, 0m, "cpf", 11.25m, 4_356.90m),
        [ChenId] = new(4_000m, 4_000m, 4_000m, 0m, 0m, "3", "55 and below", 960m, 600m, 360m, "cdac", 1.50m, 0m, "cpf", 10.00m, 3_398.50m),
        [DanielId] = new(1_200m, 1_200m, 1_200m, 0m, 0m, "1", "55 and below", 444m, 240m, 204m, "ecf", 4.00m, 0m, "cpf", 3.00m, 956.00m),
        [RizalId] = new(2_221.66m, 2_221.66m, 0m, 0m, 0m, null, null, 0m, 0m, 0m, "mbmf", 6.50m, 1.50m, "muis", 5.55m, 2_215.16m),
    };

    /// <summary>A worked run with each employee's result, so a test can read the notes the line doesn't keep.</summary>
    private sealed record Worked(PayRun Run, Dictionary<string, SgPayResult> Results)
    {
        public PayRunLine Line(string id) => Run.Lines.Single(l => l.EmployeeId == id);

        public SgPayLine Sg(string id) => Line(id).Sg!;

        public IReadOnlyList<SgNote> Notes(string id) => Results[id].Notes;
    }

    // Works out a run as the pay run service does: each line from the employee's earlier lines this year and this wage month, then the run's settling.
    private static Worked Work(IReadOnlyList<Employee> staff, DateTime wageMonth, DateTime payDate, IReadOnlyList<PayRun> before,
        Action<PayRunLine>? enter = null, SgPayrollSetup? setup = null)
    {
        SgPayrollRateTable rates = SgSampleStaff.Rates(wageMonth.Year);
        var run = new PayRun
        {
            Id = $"RUN-{wageMonth:yyyyMM}-{before.Count + 1}",
            PayDate = payDate,
            PeriodStart = wageMonth,
            PeriodEnd = wageMonth.AddMonths(1).AddDays(-1),
            RateEditionId = rates.EditionId,
        };
        List<PayRunLine> earlier = [.. before.SelectMany(r => r.Lines)];
        List<PayRunLine> sameMonth = [.. earlier.Where(l => l.Sg!.WageMonth == wageMonth)];
        var results = new Dictionary<string, SgPayResult>();
        foreach (Employee employee in staff)
        {
            PayRunLine line = Line(employee);
            enter?.Invoke(line);
            var input = new SgPayInput(employee, line, payDate, wageMonth, rates,
                [.. earlier.Where(l => l.EmployeeId == employee.Id && l.Sg!.WageMonth.Year == wageMonth.Year && l.Sg!.WageMonth < wageMonth)])
            {
                Setup = setup ?? Setup(),
                EarlierThisWageMonth = [.. sameMonth.Where(l => l.EmployeeId == employee.Id)],
            };
            SgPayResult result = Engine.Calculate(input);
            line.GrossPay = result.GrossPay;
            line.NetPay = result.NetPay;
            line.Sg = result.Sg;
            run.Lines.Add(line);
            results[employee.Id] = result;
        }

        Engine.SettleRun(run, sameMonth, rates);
        return new Worked(run, results);
    }

    private static (Worked October, Worked November, Worked December) SampleQuarter()
    {
        List<Employee> staff = Staff();
        Worked october = Work(staff, October, OctoberPayDate, []);
        Worked november = Work(staff, November, NovemberPayDate, [october.Run]);
        Worked december = Work(staff, December, DecemberPayDate, [october.Run, november.Run], EnterDecember);
        return (october, november, december);
    }

    private static void AssertMonth(Expected expected, Worked worked, string id)
    {
        PayRunLine line = worked.Line(id);
        SgPayLine sg = line.Sg!;
        Assert.Equal(expected.Gross, line.GrossPay);
        Assert.Equal((expected.Ow, expected.OwSubject, expected.Aw, expected.AwSubject), (sg.Ow, sg.OwSubject, sg.Aw, sg.AwSubject));
        Assert.Equal((expected.Table, expected.Band), (sg.CpfTable, sg.CpfBand));
        Assert.Equal((expected.Cpf, expected.CpfEmployee, expected.CpfEmployer), (sg.CpfTotal, sg.CpfEmployee, sg.CpfEmployer));
        Assert.Equal((expected.Cpf, expected.CpfEmployee), (Total(sg, SgStatutoryCodes.Cpf), EmployeeShare(sg, SgStatutoryCodes.Cpf)));
        PayrollStatutoryLine fund = Assert.Single(sg.Statutory, s => s.Code is SgStatutoryCodes.Cdac or SgStatutoryCodes.Ecf or SgStatutoryCodes.Mbmf or SgStatutoryCodes.Sinda);
        Assert.Equal((expected.Fund, expected.FundAmount, 0m, expected.FundAgency), (fund.Code, fund.Employee, fund.Employer, fund.AgencyId));
        Assert.Equal(expected.Mendaki, sg.MbmfMendaki);
        PayrollStatutoryLine sdl = Assert.Single(sg.Statutory, s => s.Code == SgStatutoryCodes.Sdl);
        Assert.Equal((0m, expected.Sdl), (sdl.Employee, sdl.Employer));
        Assert.Equal(expected.Net, line.NetPay);
        Assert.Equal(line.GrossPay - sg.EmployeeShare, line.NetPay);
        Assert.Empty(sg.AwTopUp);
        Assert.Equal(0m, sg.ExcessCpf);
    }

    private static decimal Total(SgPayLine sg, string code) => sg.Statutory.Where(s => s.Code == code).Sum(s => s.Employee + s.Employer);

    private static decimal EmployeeShare(SgPayLine sg, string code) => sg.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    private static IEnumerable<PayrollStatutoryLine> Statutory(PayRun run) => run.Lines.SelectMany(l => l.Sg!.Statutory);

    private static decimal Owed(PayRun run, string agency) => Statutory(run).Where(s => s.AgencyId == agency).Sum(s => s.Employee + s.Employer);

    private static decimal Code(PayRun run, string code) => Statutory(run).Where(s => s.Code == code).Sum(s => s.Employee + s.Employer);

    private static Employee Person(string id, DateTime started, params (DateTime From, decimal Basic)[] salaries) => new()
    {
        Id = id,
        Name = id,
        StartDate = started,
        Sg = new SgEmployee
        {
            IdNumber = "S1234567D",
            Citizenship = SgCitizenship.Citizen,
            DateOfBirth = new DateTime(1990, 1, 15),
            Race = SgRace.Other,
            Salaries = [.. salaries.Select(s => Salary(s.From, ("basic", s.Basic)))],
        },
    };

    [Theory]
    [InlineData(FarahId)]
    [InlineData(TanId)]
    [InlineData(NurulId)]
    [InlineData(ArjunId)]
    [InlineData(ChenId)]
    [InlineData(DanielId)]
    [InlineData(RizalId)]
    public void OctoberAndNovemberLinesForEachEmployee(string id)
    {
        (Worked october, Worked november, _) = SampleQuarter();

        AssertMonth(NormalMonth[id], october, id);
        AssertMonth(NormalMonth[id], november, id);
    }

    [Fact]
    public void OctoberTotalsAndSdlRounding()
    {
        PayRun october = SampleQuarter().October.Run;

        Assert.Equal(26_950.00m, october.TotalGross);
        Assert.Equal(8_344m, Code(october, SgStatutoryCodes.Cpf));
        Assert.Equal(4_582m, Statutory(october).Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employee));
        Assert.Equal(3_762m, Statutory(october).Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employer));
        Assert.Equal(56.00m, Statutory(october).Where(s => s.Code is SgStatutoryCodes.Cdac or SgStatutoryCodes.Ecf or SgStatutoryCodes.Mbmf or SgStatutoryCodes.Sinda).Sum(s => s.Employee));
        Assert.Equal(54.38m, Code(october, SgStatutoryCodes.Sdl));
        PayrollStatutoryLine rounding = Assert.Single(Statutory(october), s => s.Code == SgStatutoryCodes.SdlRounding);
        Assert.Equal((0m, -0.38m, "cpf"), (rounding.Employee, rounding.Employer, rounding.AgencyId));
        Assert.Contains(rounding, october.Lines[0].Sg!.Statutory);
        Assert.Equal(FarahId, october.Lines[0].EmployeeId);
        Assert.Equal(22_312.00m, october.TotalNetPay);
        Assert.Equal(8_449.50m, Owed(october, SgAgencies.Cpf));
        Assert.Equal(4.50m, Owed(october, SgAgencies.Muis));
    }

    [Theory]
    [InlineData(FarahId)]
    [InlineData(TanId)]
    [InlineData(NurulId)]
    [InlineData(ArjunId)]
    [InlineData(ChenId)]
    [InlineData(DanielId)]
    [InlineData(RizalId)]
    public void DecemberLineForEachEmployee(string id)
    {
        AssertMonth(DecemberMonth[id], SampleQuarter().December, id);
    }

    [Fact]
    public void DecemberTotalsWithFarahsAwSubjectAndTheSdlRounding()
    {
        PayRun december = SampleQuarter().December.Run;

        Assert.Equal(6_000m, december.Lines[0].Sg!.AwSubject);
        Assert.Equal(14_103m, Code(december, SgStatutoryCodes.Cpf));
        Assert.Equal(7_653m, Statutory(december).Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employee));
        Assert.Equal(6_450m, Statutory(december).Where(s => s.Code == SgStatutoryCodes.Cpf).Sum(s => s.Employer));
        Assert.Equal(72.00m, Statutory(december).Where(s => s.Code is SgStatutoryCodes.Cdac or SgStatutoryCodes.Ecf or SgStatutoryCodes.Mbmf or SgStatutoryCodes.Sinda).Sum(s => s.Employee));
        Assert.Equal(63.55m, Code(december, SgStatutoryCodes.Sdl));
        PayrollStatutoryLine rounding = Assert.Single(Statutory(december), s => s.Code == SgStatutoryCodes.SdlRounding);
        Assert.Equal(-0.55m, rounding.Employer);
        Assert.Contains(rounding, december.Lines.Single(l => l.EmployeeId == FarahId).Sg!.Statutory);
        Assert.DoesNotContain(Statutory(december), s => s.Code == SgStatutoryCodes.CpfAwTopUp);

        Assert.Equal(47_360.56m, december.TotalGross);
        Assert.Equal(39_635.56m, december.TotalNetPay);
        Assert.Equal(6_513.00m, december.TotalEmployerShare);
        Assert.Equal(53_873.56m, december.TotalCost);
        Assert.Equal(14_231.50m, Owed(december, SgAgencies.Cpf));
        Assert.Equal(6.50m, Owed(december, SgAgencies.Muis));

        var byPaymentCode = Statutory(december).Where(s => s.AgencyId == SgAgencies.Cpf)
            .GroupBy(s => SgStatutoryCodes.PaymentCode(s.Code))
            .ToDictionary(g => g.Key!, g => g.Sum(s => s.Employee + s.Employer));
        Assert.Equal(new Dictionary<string, decimal> { ["01"] = 14_103.00m, ["02"] = 48.00m, ["03"] = 9.00m, ["04"] = 4.50m, ["05"] = 4.00m, ["11"] = 63.00m }, byPaymentCode);
    }

    [Fact]
    public void DecemberEarningsAndRatesOfPay()
    {
        Worked december = SampleQuarter().December;

        SgPayLine nurul = december.Sg(NurulId);
        Assert.Equal([("Basic salary", 3_200m), ("Transport allowance", 150m), ("Annual wage supplement", 3_200m)], nurul.Earnings.Select(e => (e.Name, e.Amount)));
        Assert.Equal([SgCpfWage.Ordinary, SgCpfWage.Ordinary, SgCpfWage.Additional], nurul.Earnings.Select(e => e.Cpf));

        SgPayLine arjun = december.Sg(ArjunId);
        Assert.Equal(12.59m, arjun.HourlyBasic);
        SgEarning overtime = Assert.Single(arjun.Earnings, e => e.Role == SgItemRole.Overtime);
        Assert.Equal((10m, 18.89m, 188.90m, SgCpfWage.Ordinary), (overtime.Quantity, overtime.Rate, overtime.Amount, overtime.Cpf));

        SgPayLine rizal = december.Sg(RizalId);
        Assert.Equal((27m, 9.44m, 69.23m, 69.23m), (rizal.WorkingDays, rizal.HourlyBasic, rizal.DailyBasic, rizal.DailyGross));
        Assert.Equal([("basic", 1_800m), ("overtime", 283.20m), ("rest-day", 138.46m)], rizal.Earnings.Select(e => (e.ItemId, e.Amount)));
        SgEarning restDay = rizal.Earnings.Single(e => e.Role == SgItemRole.RestDay);
        Assert.Equal((2m, 69.23m), (restDay.Quantity, restDay.Rate));

        SgEarning daniel = Assert.Single(december.Sg(DanielId).Earnings);
        Assert.Equal(("basic", 96m, 12.50m, 1_200m), (daniel.ItemId, daniel.Quantity, daniel.Rate, daniel.Amount));

        Assert.Equal(23m, december.Sg(FarahId).WorkingDays);
        Assert.Equal(December, december.Sg(FarahId).WageMonth);
    }

    [Fact]
    public void DecemberNotes()
    {
        Worked december = SampleQuarter().December;

        SgNote band = Assert.Single(december.Notes(ArjunId), n => n.Kind == SgNoteKind.NewAgeBand);
        Assert.Equal((false, 60m, new DateTime(2026, 12, 1), "Above 60 to 65"), (band.Blocks, band.Amount, band.Date, band.Detail));
        SgNote ceiling = Assert.Single(december.Notes(FarahId), n => n.Kind == SgNoteKind.AwCeilingReached);
        Assert.Equal((false, 6_000m), (ceiling.Blocks, ceiling.Amount));
        Assert.Single(december.Notes(RizalId), n => n.Kind == SgNoteKind.NoCpfForeigner && !n.Blocks);
        SgNote direct = Assert.Single(december.Notes(RizalId), n => n.Kind == SgNoteKind.FundPaidDirect);
        Assert.Equal((false, 6.50m, SgStatutoryCodes.Mbmf), (direct.Blocks, direct.Amount, direct.Detail));
        SgNote prYear = Assert.Single(december.Notes(ChenId), n => n.Kind == SgNoteKind.PrYear);
        Assert.Equal((2m, new DateTime(2027, 8, 31)), (prYear.Amount, prYear.Date));

        Assert.DoesNotContain(december.Notes(TanId), n => n.Kind is SgNoteKind.AwCeilingReached or SgNoteKind.NewAgeBand);
        Assert.DoesNotContain(december.Results.Values.SelectMany(r => r.Notes), n => n.Blocks);
        Assert.All(december.Results, r => Assert.All(r.Value.Notes, n => Assert.Equal(r.Key, n.EmployeeId)));

        SgNote rounded = Assert.Single(SgPayrollEngine.RunNotes(december.Run, []));
        Assert.Equal((SgNoteKind.SdlRounded, 63.55m), (rounded.Kind, rounded.Amount));
    }

    [Fact]
    public void ArjunChangesBandOnlyInDecember()
    {
        (Worked october, Worked november, _) = SampleQuarter();

        Assert.DoesNotContain(october.Notes(ArjunId), n => n.Kind == SgNoteKind.NewAgeBand);
        Assert.DoesNotContain(november.Notes(ArjunId), n => n.Kind == SgNoteKind.NewAgeBand);
    }

    [Fact]
    public void ArjunInJanuary2027()
    {
        Worked january = Work([Arjun()], new DateTime(2027, 1, 1), new DateTime(2027, 1, 29), []);

        SgPayLine arjun = january.Sg(ArjunId);
        Assert.Equal(("1", "Above 60 to 65"), (arjun.CpfTable, arjun.CpfBand));
        Assert.Equal((624m, 312m, 312m), (arjun.CpfTotal, arjun.CpfEmployee, arjun.CpfEmployer));
        Assert.Equal("SG-2027", january.Run.RateEditionId);
        Assert.DoesNotContain(january.Notes(ArjunId), n => n.Kind == SgNoteKind.NewAgeBand);
    }

    [Fact]
    public void MomsItemisedPayslipSample()
    {
        // MOM's Tan Ah Kow: basic 2,000, transport 300, a 200 uniform allowance this month, 5 hours overtime, a 3,000 bonus and a 200 advance; no fund.
        Employee tan = Person("MOM-1", new DateTime(2020, 1, 1));
        tan.Sg!.Race = SgRace.Chinese;
        tan.Sg.Funds = [new SgFundChoice { Fund = SgFund.Cdac, Mode = SgFundMode.OptedOut }];
        tan.Sg.Salaries = [Salary(new DateTime(2020, 1, 1), ("basic", 2_000m), ("transport", 300m))];
        SgPayrollSetup setup = Setup();
        setup.PayItems.Add(new SgPayItem
        {
            Id = "uniform", Name = "Uniform allowance", Role = SgItemRole.Custom, PaidAs = SgPaidAs.OneOff, Cpf = SgCpfWage.Ordinary, Ir8aBox = SgIr8aBox.Allowances,
        });

        Worked september = Work([tan], new DateTime(2026, 9, 1), new DateTime(2026, 9, 30), [], line =>
        {
            line.Sg!.OvertimeHours = 5m;
            line.Sg.OneOffs.Add(new SgEarning { ItemId = "uniform", Amount = 200m });
            line.Sg.OneOffs.Add(new SgEarning { ItemId = "bonus", Amount = 3_000m });
            line.Sg.Deductions.Add(new SgDeduction { Kind = SgDeductionKind.Advance, Name = "Advance", Amount = 200m });
        }, setup);

        SgPayLine sg = september.Sg("MOM-1");
        Assert.Equal(78.70m, sg.Earnings.Single(e => e.Role == SgItemRole.Overtime).Amount);
        Assert.Equal((2_578.70m, 3_000m), (sg.Ow, sg.Aw));
        Assert.Equal(5_578.70m, september.Line("MOM-1").GrossPay);
        Assert.Equal((2_064m, 1_115m, 949m), (sg.CpfTotal, sg.CpfEmployee, sg.CpfEmployer));
        Assert.Equal(4_263.70m, september.Line("MOM-1").NetPay);
        Assert.DoesNotContain(sg.Statutory, s => s.Code == SgStatutoryCodes.Cdac);
        Assert.DoesNotContain(september.Notes("MOM-1"), n => n.Kind == SgNoteKind.DeductionOverLimit);
    }

    [Fact]
    public void ASecondDecemberRunForTansExtraBonus()
    {
        (Worked october, Worked november, Worked december) = SampleQuarter();

        Worked second = Work([Tan()], December, DecemberPayDate, [october.Run, november.Run, december.Run],
            line => line.Sg!.OneOffs.Add(new SgEarning { ItemId = "bonus", Amount = 1_000m }));

        SgPayLine first = december.Sg(TanId), tan = second.Sg(TanId);
        Assert.Equal((5_200m, 6_200m), (first.Ow + tan.Ow, first.Aw + tan.Aw));
        Assert.Equal((4_218m, 2_280m), (first.CpfTotal + tan.CpfTotal, first.CpfEmployee + tan.CpfEmployee));
        Assert.Equal((370m, 200m, 170m), (tan.CpfTotal, tan.CpfEmployee, tan.CpfEmployer));
        Assert.Equal((370m, 200m), (Total(tan, SgStatutoryCodes.Cpf), EmployeeShare(tan, SgStatutoryCodes.Cpf)));
        Assert.Equal(0m, Total(tan, SgStatutoryCodes.Sdl));
        Assert.Equal(0m, Total(tan, SgStatutoryCodes.Cdac));
        Assert.DoesNotContain(second.Run.Lines[0].Sg!.Statutory, s => s.Code == SgStatutoryCodes.SdlRounding);
        Assert.Equal((1_000m, 800m), (second.Line(TanId).GrossPay, second.Line(TanId).NetPay));
        Assert.Empty(SgPayrollEngine.RunNotes(second.Run, december.Run.Lines));
    }

    [Fact]
    public void AnIncompleteMonthForSomeoneJoiningOnTheFifteenth()
    {
        Worked december = Work([Person("NEW-1", new DateTime(2026, 12, 15), (new DateTime(2026, 12, 15), 3_000m))], December, DecemberPayDate, []);

        SgPayLine sg = december.Sg("NEW-1");
        Assert.Equal(23m, sg.WorkingDays);
        Assert.Equal(1_695.65m, Assert.Single(sg.Earnings).Amount);
        Assert.Equal(1_695.65m, december.Line("NEW-1").GrossPay);
    }

    [Fact]
    public void ARaiseMidMonthIsSplitByWorkingDays()
    {
        // Derived, not a design figure: 11 working days at 3,000 and 12 at 3,300 out of December's 23, (33,000 + 39,600) ÷ 23 = 3,156.52.
        Employee raised = Person("RAISE-1", new DateTime(2020, 1, 1), (new DateTime(2020, 1, 1), 3_000m), (new DateTime(2026, 12, 16), 3_300m));

        Worked december = Work([raised], December, DecemberPayDate, []);

        Assert.Equal(3_156.52m, Assert.Single(december.Sg("RAISE-1").Earnings).Amount);
    }

    [Fact]
    public void AwExample9AsMonthlyLines()
    {
        // CPF's AW Example 9: OW 10,000 a month, the AW below, the last day set in June and 62,372.64 of AW paid in July after leaving.
        Employee employee = Person("AW-9", new DateTime(2020, 1, 1), (new DateTime(2020, 1, 1), 10_000m));
        decimal[] aw = [2_850.60m, 3_753.82m, 25_000m, 6_022.94m, 0m, 0m, 62_372.64m];
        (decimal Total, decimal Employee)[] expected = [(4_015m, 2_170m), (4_125m, 2_229m), (2_960m, 1_600m), (2_960m, 1_600m), (2_960m, 1_600m), (2_960m, 1_600m), (6_058m, 3_274m)];
        var worked = new List<Worked>();
        for (int month = 1; month <= 7; month++)
        {
            if (month == 6)
                employee.EndDate = new DateTime(2026, 6, 30);
            var wageMonth = new DateTime(2026, month, 1);
            decimal bonus = aw[month - 1];
            worked.Add(Work([employee], wageMonth, wageMonth.AddMonths(1).AddDays(-1), [.. worked.Select(w => w.Run)], line =>
            {
                if (bonus != 0m)
                    line.Sg!.OneOffs.Add(new SgEarning { ItemId = "bonus", Amount = bonus });
            }));
            SgPayLine sg = worked[^1].Sg("AW-9");
            Assert.Equal(expected[month - 1], (sg.CpfTotal, sg.CpfEmployee));
        }

        SgPayLine february = worked[1].Sg("AW-9"), june = worked[5].Sg("AW-9"), july = worked[6].Sg("AW-9");
        Assert.Equal(3_149.40m, february.AwSubject);
        Assert.Equal([new DateTime(2026, 2, 1), new DateTime(2026, 3, 1), new DateTime(2026, 4, 1)], june.AwTopUp.Select(t => t.Month));
        Assert.Equal((11_702m, 6_325m), (june.AwTopUp.Sum(t => t.Total), june.AwTopUp.Sum(t => t.Employee)));
        PayrollStatutoryLine topUp = Assert.Single(june.Statutory, s => s.Code == SgStatutoryCodes.CpfAwTopUp);
        Assert.Equal((6_325m, 5_377m, SgAgencies.Cpf), (topUp.Employee, topUp.Employer, topUp.AgencyId));
        Assert.Single(worked[5].Notes("AW-9"), n => n.Kind == SgNoteKind.AwTopUp && n.Amount == 11_702m);
        Assert.Equal(0m, june.ExcessCpf);
        Assert.Equal(16_372.64m, july.AwSubject);
        Assert.Equal((6_058m, 3_274m, 2_784m), (july.CpfTotal, july.CpfEmployee, july.CpfEmployer));
        Assert.Empty(july.AwTopUp);
        Assert.Empty(worked.Take(5).SelectMany(w => w.Run.Lines).SelectMany(l => l.Sg!.AwTopUp));
    }

    [Fact]
    public void RizalsFinalPayInFebruary2027()
    {
        Employee rizal = Rizal();
        SetRizalLeaving(rizal);

        Worked february = Work([rizal], new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), [], line =>
        {
            line.Sg!.LeaveNotTakenDays = 3m;
            line.Sg.HeldForTaxClearance = true;
        });

        SgPayLine sg = february.Sg(RizalId);
        Assert.Equal(24m, sg.WorkingDays);
        Assert.Equal([("basic", 1_725.00m), ("leave-not-taken", 207.69m)], sg.Earnings.Select(e => (e.ItemId, e.Amount)));
        Assert.Equal(SgCpfWage.Additional, sg.Earnings[1].Cpf);
        Assert.Equal(1_932.69m, february.Line(RizalId).GrossPay);
        Assert.Equal(4.50m, Total(sg, SgStatutoryCodes.Mbmf));
        Assert.Equal(4.83m, Total(sg, SgStatutoryCodes.Sdl));
        Assert.Equal(1_928.19m, february.Line(RizalId).NetPay);
        Assert.True(sg.HeldForTaxClearance);
        Assert.Single(february.Notes(RizalId), n => n.Kind == SgNoteKind.HeldForTaxClearance && !n.Blocks);
    }

    [Fact]
    public void SdlGoesToTheAgencyByPayNowWhenNobodyThisMonthHasCpf()
    {
        Employee rizal = Rizal();
        SetRizalLeaving(rizal);

        PayRun alone = Work([rizal], new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), [], line => line.Sg!.LeaveNotTakenDays = 3m).Run;

        Assert.All(alone.Lines[0].Sg!.Statutory.Where(s => s.Code is SgStatutoryCodes.Sdl or SgStatutoryCodes.SdlRounding), s => Assert.Equal(SgAgencies.Swda, s.AgencyId));
        Assert.Equal(-0.83m, Code(alone, SgStatutoryCodes.SdlRounding));
        IReadOnlyList<SgNote> notes = SgPayrollEngine.RunNotes(alone, []);
        Assert.Equal(4.00m, Assert.Single(notes, n => n.Kind == SgNoteKind.SdlPaidDirect).Amount);
        Assert.Equal(4.83m, Assert.Single(notes, n => n.Kind == SgNoteKind.SdlRounded).Amount);

        PayRun others = Work([.. Staff().Where(e => e.Id != RizalId)], new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), []).Run;
        PayRun after = Work([rizal], new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), [others], line => line.Sg!.LeaveNotTakenDays = 3m).Run;
        Assert.Equal(SgAgencies.Cpf, Assert.Single(after.Lines[0].Sg!.Statutory, s => s.Code == SgStatutoryCodes.Sdl).AgencyId);
    }

    [Fact]
    public void ACitizenWithNoDateOfBirthBlocksApprove()
    {
        Employee tan = Tan();
        tan.Sg!.DateOfBirth = null;

        Worked december = Work([tan], December, DecemberPayDate, []);

        SgNote note = Assert.Single(december.Notes(TanId), n => n.Kind == SgNoteKind.MissingDateOfBirth);
        Assert.True(note.Blocks);
        Assert.DoesNotContain(december.Sg(TanId).Statutory, s => s.Code == SgStatutoryCodes.Cpf);
    }

    [Fact]
    public void APermanentResidentWithNoPrDateAWrongCheckLetterAndAnEmptySetupBlockApprove()
    {
        Employee chen = Chen();
        chen.Sg!.PrSince = null;
        Employee wrongLetter = Person("BAD-1", new DateTime(2020, 1, 1), (new DateTime(2020, 1, 1), 3_000m));
        wrongLetter.Sg!.IdNumber = "S1234567A";

        Worked december = Work([chen, wrongLetter], December, DecemberPayDate, [], setup: new SgPayrollSetup());

        Assert.Single(december.Notes(ChenId), n => n.Kind == SgNoteKind.MissingPrSince && n.Blocks);
        Assert.Single(december.Notes("BAD-1"), n => n.Kind == SgNoteKind.BadIdCheckLetter && n.Blocks);
        Assert.All(december.Results.Values, r => Assert.Single(r.Notes, n => n.Kind == SgNoteKind.MissingSetup && n.Blocks));
        Assert.DoesNotContain(december.Notes(ChenId), n => n.Kind == SgNoteKind.BadIdCheckLetter);
    }

    [Fact]
    public void ReviewWarningsForOvertimeALatePayDateALateBonusAndDeductions()
    {
        Employee nurul = Nurul();

        Worked late = Work([nurul], November, new DateTime(2026, 12, 9), [], line =>
        {
            line.Sg!.OvertimeHours = 73m;
            line.Sg.OneOffs.Add(new SgEarning { ItemId = "bonus", Amount = 500m });
            line.Sg.Deductions.Add(new SgDeduction { Kind = SgDeductionKind.Damage, Name = "Broken mixer", Amount = 2_000m });
        });

        IReadOnlyList<SgNote> notes = late.Notes(NurulId);
        Assert.Equal(73m, Assert.Single(notes, n => n.Kind == SgNoteKind.OvertimeOver72).Amount);
        Assert.Equal(new DateTime(2026, 11, 30), Assert.Single(notes, n => n.Kind == SgNoteKind.BonusAfterMonth).Date);
        Assert.Single(notes, n => n.Kind == SgNoteKind.PayDateLate);
        Assert.Single(notes, n => n.Kind == SgNoteKind.DeductionOverLimit);
        Assert.DoesNotContain(notes, n => n.Blocks);
        Assert.Equal(late.Line(NurulId).GrossPay - late.Sg(NurulId).EmployeeShare - 2_000m, late.Line(NurulId).NetPay);
    }
}
