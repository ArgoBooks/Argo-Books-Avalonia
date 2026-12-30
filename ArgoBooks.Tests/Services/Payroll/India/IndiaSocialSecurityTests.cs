using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>The real engine on the built-in 2026-27 edition against the design's hand-worked December 2026 pay run.</summary>
public class IndiaSocialSecurityTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-ss-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private IndiaPayrollService Service() => new(new IndiaPayrollEngine(), new IndiaPayrollRateService(new UsCachePlatformService(_cache)));

    private PayRun December(CompanyData data, IndiaPayrollService? service = null)
    {
        service ??= Service();
        PayRun run = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate)!;
        IndiaSampleStaff.EnterDecember(run);
        service.Recalculate(data, run);
        return run;
    }

    private static decimal Employee(PayRunLine line, string code) => line.India!.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    private static decimal Employer(PayRunLine line, string code) => line.India!.Statutory.Where(s => s.Code == code).Sum(s => s.Employer);

    public static TheoryData<string> Ids() => [.. IndiaSampleStaff.Expected.Select(e => e.Id)];

    [Theory]
    [MemberData(nameof(Ids))]
    public void EachEmployeesDecemberMatchesTheHandWorkedFigures(string id)
    {
        IndiaSampleStaff.December expected = IndiaSampleStaff.Expected.Single(e => e.Id == id);
        PayRunLine line = December(IndiaSampleStaff.Company()).Lines.Single(l => l.EmployeeId == id);

        Assert.Equal(expected.Gross, line.GrossPay);
        Assert.Equal(expected.CodeWages, line.India!.CodeWages);
        Assert.Equal(expected.Pf, Employee(line, IndiaStatutoryCodes.ProvidentFund));
        Assert.Equal(expected.EmployerPf, Employer(line, IndiaStatutoryCodes.ProvidentFund));
        Assert.Equal(expected.EmployerEps, Employer(line, IndiaStatutoryCodes.Pension));
        Assert.Equal(expected.Edli, Employer(line, IndiaStatutoryCodes.Edli));
        Assert.Equal(expected.Admin, Employer(line, IndiaStatutoryCodes.PfAdmin));
        Assert.Equal(expected.Esi, Employee(line, IndiaStatutoryCodes.Esi));
        Assert.Equal(expected.EmployerEsi, Employer(line, IndiaStatutoryCodes.Esi));
    }

    [Fact]
    public void TheDecemberRunOwesEpfoAndEsicTheHandWorkedTotals()
    {
        PayRun run = December(IndiaSampleStaff.Company());
        List<IndiaStatutoryLine> all = [.. run.Lines.SelectMany(l => l.India!.Statutory)];

        Assert.Equal(2_50_505m, run.TotalGross);
        Assert.Equal(12_772m, all.Where(s => s.Code == IndiaStatutoryCodes.ProvidentFund).Sum(s => s.Employee));
        Assert.Equal(4_701m, all.Where(s => s.Code == IndiaStatutoryCodes.Pension).Sum(s => s.Employer));
        Assert.Equal(8_071m, all.Where(s => s.Code == IndiaStatutoryCodes.ProvidentFund).Sum(s => s.Employer));
        Assert.Equal(532m, all.Where(s => s.Code == IndiaStatutoryCodes.Edli).Sum(s => s.Employer));
        Assert.Equal(532m, all.Where(s => s.Code == IndiaStatutoryCodes.PfAdmin).Sum(s => s.Employer));
        Assert.Equal(425m, all.Where(s => s.Code == IndiaStatutoryCodes.Esi).Sum(s => s.Employee));
        Assert.Equal(1_835m, all.Where(s => s.Code == IndiaStatutoryCodes.Esi).Sum(s => s.Employer));
        Assert.Equal(26_608m, all.Where(s => s.AgencyId == IndiaStatutoryCodes.Epfo).Sum(s => s.Employee + s.Employer));
        Assert.Equal(2_260m, all.Where(s => s.AgencyId == IndiaStatutoryCodes.Esic).Sum(s => s.Employee + s.Employer));
    }

    [Fact]
    public void VikasMoresDayWithoutPayComesOffEachComponent()
    {
        IndiaPayLine vikas = December(IndiaSampleStaff.Company()).Lines.Single(l => l.EmployeeId == "EMP-005").India!;

        Assert.Equal([("Basic", 11_000m, 10_645m), ("House rent allowance", 4_400m, 4_258m), ("Special allowance", 6_600m, 6_387m)],
            vikas.Earnings.Select(e => (e.Name, e.MonthlyRate, e.Amount)).ToArray());
        Assert.Equal(31, vikas.DaysInMonth);
        Assert.Equal(30m, vikas.DaysPaid);
        Assert.Equal(4_258m, vikas.LeftOut);
        Assert.Equal(0m, vikas.AddedBack);
        Assert.Equal(new DateTime(2026, 12, 1), vikas.WageMonth);
    }

    [Fact]
    public void VikasMoresPayslipShowsEachComponentAndHisAttendance()
    {
        CompanyData data = IndiaSampleStaff.Company();
        PayRun run = December(data);

        IndiaPayslip slip = IndiaPayslips.For(data, run, run.Lines.Single(l => l.EmployeeId == "EMP-005"));

        Assert.Equal(
            new IndiaPayslipLine[] { new("Basic", 10_645m, 10_645m, 11_000m), new("House rent allowance", 4_258m, 4_258m, 4_400m), new("Special allowance", 6_387m, 6_387m, 6_600m) },
            slip.Earnings);
        Assert.Equal(31, slip.DaysInMonth);
        Assert.Equal(30m, slip.DaysPaid);
        Assert.Equal(1m, slip.DaysWithoutPay);
        Assert.Equal("101234567805", slip.Uan);
    }

    [Fact]
    public void AmitShindesOvertimeIsTwiceHisCodeWagesHourlyRate()
    {
        IndiaPayLine amit = December(IndiaSampleStaff.Company()).Lines.Single(l => l.EmployeeId == "EMP-004").India!;

        IndiaEarning overtime = amit.Earnings.Single(e => e.ComponentId == IndiaSalaryComponent.OvertimeId);
        Assert.Equal(715m, overtime.Amount);
        Assert.Equal(IndiaCodeWagesTreatment.Overtime, overtime.CodeWages);
        Assert.Equal(12_400m, amit.CodeWages);
    }

    [Fact]
    public void TheEsiFileFiguresAreOnTheLine()
    {
        PayRun run = December(IndiaSampleStaff.Company());

        var covered = run.Lines.Where(l => l.India!.EsiCovered)
            .Select(l => (l.EmployeeName, l.India!.DaysPaid, l.India.Statutory.Single(s => s.Code == IndiaStatutoryCodes.Esi).Wages))
            .ToArray();
        Assert.Equal([("Sneha Joshi", 31m, 15_500m), ("Amit Shinde", 31m, 12_400m), ("Vikas More", 30m, 17_032m), ("Meena Gaikwad", 31m, 11_500m)], covered);
    }

    [Fact]
    public void TheEcrFiguresAreOnTheLine()
    {
        PayRunLine priya = December(IndiaSampleStaff.Company()).Lines.Single(l => l.EmployeeId == "EMP-002");
        PayRunLine vikas = December(IndiaSampleStaff.Company()).Lines.Single(l => l.EmployeeId == "EMP-005");

        Assert.Equal("125000 25000 0 25000 3000 0 3000 0", Ecr(priya));
        Assert.Equal("21290 17032 17032 17032 2044 1419 625 1", Ecr(vikas));
    }

    private static string Ecr(PayRunLine line)
    {
        IndiaStatutoryLine Of(string code) => line.India!.Statutory.Single(s => s.Code == code);
        decimal[] fields =
        [
            line.GrossPay, Of(IndiaStatutoryCodes.ProvidentFund).Wages, Of(IndiaStatutoryCodes.Pension).Wages, Of(IndiaStatutoryCodes.Edli).Wages,
            Of(IndiaStatutoryCodes.ProvidentFund).Employee, Of(IndiaStatutoryCodes.Pension).Employer, Of(IndiaStatutoryCodes.ProvidentFund).Employer,
            line.India!.DaysWithoutPay,
        ];
        return string.Join(" ", fields.Select(f => f.ToString("0", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void ARaiseAboveTheEsiCeilingKeepsCoverToTheEndOfTheContributionPeriod()
    {
        CompanyData data = IndiaSampleStaff.Company();
        IndiaPayrollService service = Service();
        PayRun october = service.CreateDraft(data, new DateTime(2026, 10, 31), new DateTime(2026, 10, 1), new DateTime(2026, 10, 31))!;
        data.PayRuns.Add(october);
        service.ApproveAndRecord(data, october);

        Employee sneha = data.Employees.Single(e => e.Id == "EMP-003");
        sneha.India!.Salaries.Add(IndiaSampleStaff.Salary(new DateTime(2026, 11, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));
        PayRun december = December(data, service);
        PayRunLine line = december.Lines.Single(l => l.EmployeeId == "EMP-003");

        Assert.Equal(23_000m, line.India!.CodeWages);
        Assert.True(line.India.EsiCovered);
        Assert.Equal(173m, Employee(line, IndiaStatutoryCodes.Esi));
        Assert.Equal(748m, Employer(line, IndiaStatutoryCodes.Esi));

        PayRun march = service.CreateDraft(data, new DateTime(2027, 3, 31), new DateTime(2027, 3, 1), new DateTime(2027, 3, 31))!;
        Assert.True(march.Lines.Single(l => l.EmployeeId == "EMP-003").India!.EsiCovered);
    }

    [Fact]
    public void ARaiseAfterThePeriodStartsKeepsCoverInItsFirstMonth()
    {
        CompanyData data = IndiaSampleStaff.Company();
        Employee sneha = data.Employees.Single(e => e.Id == "EMP-003");
        sneha.India!.Salaries.Add(IndiaSampleStaff.Salary(new DateTime(2026, 10, 15), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));

        PayRun october = Service().CreateDraft(data, new DateTime(2026, 10, 31), new DateTime(2026, 10, 1), new DateTime(2026, 10, 31))!;
        PayRunLine line = october.Lines.Single(l => l.EmployeeId == "EMP-003");

        Assert.Equal(19_613m, line.India!.CodeWages);
        Assert.True(line.India.EsiCovered);
        Assert.Equal(148m, Employee(line, IndiaStatutoryCodes.Esi));
        Assert.Equal(638m, Employer(line, IndiaStatutoryCodes.Esi));
    }

    [Fact]
    public void EsiPaidBeforeArgoBooksKeepsCoverToTheEndOfThePeriod()
    {
        CompanyData data = IndiaSampleStaff.Company();
        Employee sneha = data.Employees.Single(e => e.Id == "EMP-003");
        sneha.India!.Salaries = [IndiaSampleStaff.Salary(new DateTime(2026, 11, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m))];
        sneha.India.TaxYears.Add(new IndiaTaxYearDetails
        {
            TaxYear = "2026-27",
            PaidBeforeArgo =
            [
                new IndiaEarlierMonth { Month = new DateTime(2026, 10, 31), Gross = 19_500m, ProvidentFund = 1_860m, Esi = 117m },
                new IndiaEarlierMonth { Month = new DateTime(2026, 11, 30), Gross = 28_000m, ProvidentFund = 2_760m, Esi = 173m },
            ],
        });

        PayRunLine line = December(data).Lines.Single(l => l.EmployeeId == "EMP-003");

        Assert.True(line.India!.EsiCovered);
        Assert.Equal(173m, Employee(line, IndiaStatutoryCodes.Esi));
        Assert.Equal(748m, Employer(line, IndiaStatutoryCodes.Esi));
    }

    [Fact]
    public void ASeptemberJoinerAfterTheSeventeenthHasTheNewPfCeilingOnAllTheirWages()
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Employees.Add(IndiaSampleStaff.Person("EMP-007", "Kiran Rao", new DateTime(2026, 9, 20), pension: false,
            IndiaSampleStaff.Salary(new DateTime(2026, 9, 20), ("basic", 30_000m), ("hra", 12_000m), ("special", 18_000m))));

        PayRun september = Service().CreateDraft(data, new DateTime(2026, 9, 30), new DateTime(2026, 9, 1), new DateTime(2026, 9, 30))!;
        PayRunLine line = september.Lines.Single(l => l.EmployeeId == "EMP-007");

        Assert.Equal(17_600m, line.India!.CodeWages);
        Assert.Equal(17_600m, line.India.Statutory.Single(s => s.Code == IndiaStatutoryCodes.ProvidentFund).Wages);
        Assert.Equal(2_112m, Employee(line, IndiaStatutoryCodes.ProvidentFund));
    }

    [Fact]
    public void ASeptemberLeaverBeforeTheSeventeenthKeepsTheOldPfCeiling()
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Employees.Single(e => e.Id == "EMP-002").EndDate = new DateTime(2026, 9, 10);

        PayRun september = Service().CreateDraft(data, new DateTime(2026, 9, 30), new DateTime(2026, 9, 1), new DateTime(2026, 9, 30))!;
        PayRunLine line = september.Lines.Single(l => l.EmployeeId == "EMP-002");

        Assert.Equal(15_000m, line.India!.Statutory.Single(s => s.Code == IndiaStatutoryCodes.ProvidentFund).Wages);
        Assert.Equal(1_800m, Employee(line, IndiaStatutoryCodes.ProvidentFund));
    }

    [Fact]
    public void AVoidedRunAndItsReversalGiveNoEsiCover()
    {
        CompanyData data = IndiaSampleStaff.Company();
        IndiaPayrollService service = Service();
        PayRun october = service.CreateDraft(data, new DateTime(2026, 10, 31), new DateTime(2026, 10, 1), new DateTime(2026, 10, 31))!;
        data.PayRuns.Add(october);
        service.ApproveAndRecord(data, october);

        // October went out on Sneha's old salary, so it is voided and paid again on the ₹28,000 she was on from the 1st.
        data.Employees.Single(e => e.Id == "EMP-003").India!.Salaries
            .Add(IndiaSampleStaff.Salary(new DateTime(2026, 10, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));
        service.Void(data, october);
        PayRun again = service.CreateDraft(data, new DateTime(2026, 10, 31), new DateTime(2026, 10, 1), new DateTime(2026, 10, 31))!;

        Assert.False(again.Lines.Single(l => l.EmployeeId == "EMP-003").India!.EsiCovered);
    }

    [Fact]
    public void WagesAboveTheEsiCeilingAtTheStartOfAPeriodAreNotCovered()
    {
        CompanyData data = IndiaSampleStaff.Company();
        Employee sneha = data.Employees.Single(e => e.Id == "EMP-003");
        sneha.India!.Salaries.Add(IndiaSampleStaff.Salary(new DateTime(2026, 10, 1), ("basic", 14_000m), ("hra", 5_000m), ("special", 9_000m)));

        PayRunLine line = December(data).Lines.Single(l => l.EmployeeId == "EMP-003");

        Assert.False(line.India!.EsiCovered);
        Assert.DoesNotContain(line.India.Statutory, s => s.Code == IndiaStatutoryCodes.Esi);
    }

    [Fact]
    public void ASecondRunInTheSameMonthIsChargedOnlyWhatTheMonthStillOwes()
    {
        CompanyData data = IndiaSampleStaff.Company();
        IndiaPayrollService service = Service();
        PayRun settlement = service.CreateDraft(data, new DateTime(2026, 12, 15), IndiaSampleStaff.PeriodStart, new DateTime(2026, 12, 15), ["EMP-006"])!;
        data.PayRuns.Add(settlement);
        service.ApproveAndRecord(data, settlement);

        PayRun rest = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate,
            ["EMP-001", "EMP-002", "EMP-003", "EMP-004", "EMP-005"])!;
        IndiaSampleStaff.EnterDecember(rest);
        service.Recalculate(data, rest);

        decimal settlementAdmin = settlement.Lines.Sum(l => Employer(l, IndiaStatutoryCodes.PfAdmin));
        decimal restWages = rest.Lines.Sum(l => l.India!.Statutory.Where(s => s.Code == IndiaStatutoryCodes.PfAdmin).Sum(s => s.Wages));
        decimal settlementWages = settlement.Lines.Sum(l => l.India!.Statutory.Where(s => s.Code == IndiaStatutoryCodes.PfAdmin).Sum(s => s.Wages));
        Assert.Equal(500m, settlementAdmin);
        Assert.Equal(Math.Max(500m, Math.Round((restWages + settlementWages) * 0.005m, MidpointRounding.AwayFromZero)) - 500m,
            rest.Lines.Sum(l => Employer(l, IndiaStatutoryCodes.PfAdmin)));
    }

    [Fact]
    public void PayingTheSamePersonTwiceInAMonthTakesOnlyWhatTheWholeMonthStillOwes()
    {
        CompanyData data = IndiaSampleStaff.Company();
        IndiaPayrollService service = Service();
        PayRun first = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate, ["EMP-005"])!;
        data.PayRuns.Add(first);
        service.ApproveAndRecord(data, first);

        PayRunLine line = service.CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate, ["EMP-005"])!.Lines.Single();

        // The month's ₹35,200 of Code wages reaches the ₹25,000 ceiling, of which the first run already took PF on ₹17,600.
        Assert.Equal(7_400m, line.India!.Statutory.Single(s => s.Code == IndiaStatutoryCodes.ProvidentFund).Wages);
        Assert.Equal(888m, Employee(line, IndiaStatutoryCodes.ProvidentFund));
        Assert.Equal(617m, Employer(line, IndiaStatutoryCodes.Pension));
        Assert.Equal(7_400m, line.India.Statutory.Single(s => s.Code == IndiaStatutoryCodes.Edli).Wages);
        Assert.DoesNotContain(line.India.Statutory, s => s.Code == IndiaStatutoryCodes.ProfessionalTax("MH"));
        Assert.DoesNotContain(line.India.Statutory, s => s.Code == IndiaStatutoryCodes.LabourWelfareFund("MH"));
    }

    [Fact]
    public void ASmallRunPaysTheAdminChargesMinimum()
    {
        CompanyData data = IndiaSampleStaff.Company();
        PayRun run = Service().CreateDraft(data, IndiaSampleStaff.PayDate, IndiaSampleStaff.PeriodStart, IndiaSampleStaff.PayDate, ["EMP-006"])!;

        Assert.Equal(500m, Employer(run.Lines.Single(), IndiaStatutoryCodes.PfAdmin));
        Assert.Equal(58m, Employer(run.Lines.Single(), IndiaStatutoryCodes.Edli));
    }

    [Fact]
    public void WithoutPfOrEsiInTheSetupNothingIsTaken()
    {
        CompanyData data = IndiaSampleStaff.Company();
        data.Settings.Company.IndiaPayroll = new IndiaPayrollSetup { ProvidentFund = false, Esi = false };

        PayRun run = December(data);

        Assert.All(run.Lines, l => Assert.DoesNotContain(l.India!.Statutory, s => s.AgencyId is IndiaStatutoryCodes.Epfo or IndiaStatutoryCodes.Esic));
        Assert.Equal(800m, run.Lines.SelectMany(l => l.India!.Statutory).Where(s => s.Code == "pt:MH").Sum(s => s.Employee));
        Assert.Equal(2_50_505m - run.Lines.Sum(l => l.India!.Statutory.Sum(s => s.Employee)), run.TotalNetPay);
    }

    [Fact]
    public void VoidingNegatesTheEarningsAndCodeWages()
    {
        CompanyData data = IndiaSampleStaff.Company();
        IndiaPayrollService service = Service();
        PayRun run = December(data, service);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        PayRun reversal = service.Void(data, run)!;
        IndiaPayLine vikas = reversal.Lines.Single(l => l.EmployeeId == "EMP-005").India!;

        Assert.Equal(-21_290m, vikas.Earnings.Sum(e => e.Amount));
        Assert.Equal(-17_032m, vikas.CodeWages);
        Assert.Equal(1m, vikas.DaysWithoutPay);
        Assert.True(vikas.EsiCovered);
        Assert.Equal(0m, run.Lines.Concat(reversal.Lines).Sum(l => l.India!.TotalStatutory));
    }
}
