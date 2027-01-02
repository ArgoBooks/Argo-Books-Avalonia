using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services;

// Federal figures come from the repo's 2026 edition; the states are fakes charging a flat rate (California 4%) with a 3% new employer unemployment rate.
public class UsPayrollServiceTests
{
    private static readonly DateTime PayDate = new(2026, 8, 14);

    private static CompanyData DataWithEmployee(Employee? employee = null)
    {
        var data = new CompanyData();
        data.Employees.Add(employee ?? new Employee
        {
            Id = "EMP-001",
            Name = "Casey Jones",
            Province = "CA",
            PayType = PayType.Salary,
            PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 5m, IsPercentOfGross = true }],
                SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m },
            },
        });
        return data;
    }

    private static Employee Worker(string work, string? home = null, UsEmployee? us = null, string id = "EMP-001", string name = "Nia Park") => new()
    {
        Id = id,
        Name = name,
        Province = work,
        Address = new Address { State = home ?? work },
        PayType = PayType.Salary,
        PayRate = 52_000m,
        PayFrequency = PayFrequency.Biweekly,
        Us = us ?? new UsEmployee(),
    };

    private static PayRun Draft(CompanyData data) =>
        UsTestPayroll.Service().CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;

    [Fact]
    public void UsDraftHasTaxLinesPerEmployee()
    {
        var run = Draft(DataWithEmployee());

        var line = Assert.Single(run.Lines);
        Assert.Equal("US-2026-07", run.RateEditionId);
        Assert.NotNull(line.Us);
        Assert.Equal(
            ["federal", "social-security", "medicare", "futa", "sui:CA", "state:CA"],
            line.Us!.Taxes.Select(t => t.Code).ToArray());
        Assert.Equal(2000m, line.GrossPay);

        // 401(k) 100; federal on 1,900 x 26 = 49,400 - 8,600 = 40,800: (1,240 + 20,900 x 12%) / 26 = 144.15; Social Security 124.00, Medicare 29.00; California 4% of 1,900 = 76.00.
        Assert.Equal(2000m - 100m - 144.15m - 124m - 29m - 76m, line.NetPay);
    }

    [Fact]
    public void HourlyOvertimeAndSickHoursFeedGross()
    {
        var data = DataWithEmployee(new Employee
        {
            Id = "EMP-001", Name = "Hal", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var service = UsTestPayroll.Service();
        var run = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        var line = run.Lines[0];
        line.HoursWorked = 70m;
        line.Us!.OvertimeHours = 10m;
        line.Us.SickHours = 4m;

        service.Recalculate(data, run);

        Assert.Equal(1400m + 300m + 80m, line.GrossPay);
    }

    [Fact]
    public void ApproveRecordsWageExpenseAtNetPay()
    {
        var data = DataWithEmployee();
        var service = UsTestPayroll.Service();
        var run = Draft(data);
        var net = run.Lines[0].NetPay;

        var expenses = service.ApproveAndRecord(data, run);

        Assert.Equal(PayRunStatus.Approved, run.Status);
        var expense = Assert.Single(expenses);
        Assert.Equal(net, expense.Total);
        Assert.Equal(expense.Id, run.Lines[0].ExpenseId);
    }

    [Fact]
    public void SickBalanceIsCappedAndCarriesForward()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave
        {
            Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, Cap = 3m, OpeningBalance = 2m,
        };
        var run = Draft(data);

        Assert.Equal(3m, run.Lines[0].Us!.SickBalanceAfter);
    }

    [Fact]
    public void SickCapAppliesAtEveryRun()
    {
        var data = DataWithEmployee(new Employee
        {
            Id = "EMP-001", Name = "Hal", Province = "TX", PayType = PayType.Hourly, PayRate = 20m,
            PayFrequency = PayFrequency.Biweekly,
            Us = new UsEmployee
            {
                SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, Cap = 3m, OpeningBalance = 2m },
            },
        });
        var service = UsTestPayroll.Service();
        var first = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        data.PayRuns.Add(first);
        Assert.Equal(3m, first.Lines[0].Us!.SickBalanceAfter);
        service.ApproveAndRecord(data, first);

        var second = service.CreateDraft(data, PayDate.AddDays(14), PayDate.AddDays(1), PayDate.AddDays(14))!;
        second.Lines[0].Us!.SickHours = 3m;
        service.Recalculate(data, second);

        Assert.Equal(2m, second.Lines[0].Us!.SickBalanceAfter);
    }

    [Fact]
    public void SalariedSickHoursLowerTheBalanceNotThePay()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerPayPeriod, HoursEarned = 2m, OpeningBalance = 10m };
        var service = UsTestPayroll.Service();
        var run = Draft(data);
        var line = run.Lines[0];
        var (gross, net) = (line.GrossPay, line.NetPay);

        line.Us!.SickHours = 8m;
        service.Recalculate(data, run);

        Assert.Equal(8m, line.Us.SickHours);
        Assert.Equal(0m, line.Us.SickPay);
        Assert.Equal(gross, line.GrossPay);
        Assert.Equal(net, line.NetPay);
        Assert.Equal(10m + 2m - 8m, line.Us.SickBalanceAfter);
    }

    [Fact]
    public void SalariedAccruesOnFortyHoursAWeek()
    {
        var data = DataWithEmployee();
        data.Employees[0].Us!.SickLeave = new UsSickLeave { Mode = UsSickAccrual.PerHoursWorked, HoursEarned = 1m, PerHoursWorked = 40m };

        var run = Draft(data);

        // Biweekly is 80 hours at 40 a week, so one hour per 40 worked earns 2.
        Assert.Equal(2m, run.Lines[0].Us!.SickHoursEarned);
    }

    [Fact]
    public void VoidReversesUsLines()
    {
        var data = DataWithEmployee();
        var service = UsTestPayroll.Service();
        var run = Draft(data);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);

        var reversal = service.Void(data, run)!;

        var original = run.Lines[0].Us!;
        var reversed = reversal.Lines[0].Us!;
        Assert.Equal(PayRunStatus.Void, run.Status);
        Assert.Equal(original.Taxes.Select(t => -t.Employee), reversed.Taxes.Select(t => t.Employee));
        Assert.Equal(original.Taxes.Select(t => -t.Employer), reversed.Taxes.Select(t => t.Employer));
        Assert.Equal(original.Deductions.Select(d => -d.Amount), reversed.Deductions.Select(d => d.Amount));
        Assert.Equal(-original.SickHoursEarned, reversed.SickHoursEarned);
        Assert.Equal(-original.SickHours, reversed.SickHours);
        Assert.Equal(0m, reversed.SickBalanceAfter);
        Assert.Equal(-run.Lines[0].NetPay, reversal.Lines[0].NetPay);
        Assert.Empty(data.Expenses);
    }

    [Fact]
    public void ABonusOnlyPayUsesTheFlatRateOnlyWhileARegularPayThisYearHasWithheldTax()
    {
        // Bonus 3,000 alone: 78,000 - 8,600 = 69,400; 5,800.00 + 22% x 11,500 = 8,330.00 / 26 = 320.38. After the 2,000 regular pay's 156.15: 3,000 x 22% = 660.00.
        var data = DataWithEmployee(Worker("TX"));
        var service = UsTestPayroll.Service();
        decimal BonusOnlyFederal()
        {
            PayRun bonus = service.CreateDraft(data, PayDate.AddDays(7), PayDate.AddDays(1), PayDate.AddDays(7))!;
            bonus.Lines[0].BasePay = 0m;
            bonus.Lines[0].Bonus = 3000m;
            service.Recalculate(data, bonus);
            return bonus.Lines[0].Us!.Taxes.Single(t => t.Code == "federal").Employee;
        }

        decimal before = BonusOnlyFederal();
        PayRun regular = Draft(data);
        data.PayRuns.Add(regular);
        service.ApproveAndRecord(data, regular);
        decimal after = BonusOnlyFederal();
        Assert.NotNull(service.Void(data, regular));
        decimal afterVoid = BonusOnlyFederal();

        Assert.Equal(156.15m, regular.Lines[0].Us!.FederalRegularWithholding);
        Assert.Equal(320.38m, before);
        Assert.Equal(660.00m, after);
        Assert.Equal(320.38m, afterVoid);
    }

    [Fact]
    public void ABonusOnItsOwnCheckIsAddedToTheRegularPayOfItsPeriodOrThePrecedingOne()
    {
        // Regular 1,500 with a 4,000 Step 3 credit withholds nothing; with it the 2,000 bonus is 82,400 a year: 5,800.00 + 22% x 24,500 = 11,190.00, (11,190 - 4,000) / 26 = 276.54; alone 43,400: 1,240.00 + 12% x 23,500 = 4,060.00, (4,060 - 4,000) / 26 = 2.31.
        var data = DataWithEmployee(Worker("TX", us: new UsEmployee { W4 = new UsW4 { DependentsAmount = 4000m } }));
        data.Employees[0].PayRate = 39_000m;
        var service = UsTestPayroll.Service();
        decimal BonusCheckFederal(DateTime periodStart)
        {
            PayRun bonus = service.CreateDraft(data, periodStart.AddDays(13), periodStart, periodStart.AddDays(13))!;
            bonus.Lines[0].BasePay = 0m;
            bonus.Lines[0].Bonus = 2000m;
            service.Recalculate(data, bonus);
            return bonus.Lines[0].Us!.Taxes.Single(t => t.Code == "federal").Employee;
        }

        PayRun regular = Draft(data);
        data.PayRuns.Add(regular);
        service.ApproveAndRecord(data, regular);
        decimal samePeriod = BonusCheckFederal(regular.PeriodStart);
        decimal nextPeriod = BonusCheckFederal(regular.PeriodStart.AddDays(14));
        decimal twoPeriodsLater = BonusCheckFederal(regular.PeriodStart.AddDays(28));
        Assert.NotNull(service.Void(data, regular));
        decimal afterVoid = BonusCheckFederal(regular.PeriodStart);

        Assert.Equal(0m, regular.Lines[0].Us!.Taxes.Single(t => t.Code == "federal").Employee);
        Assert.Equal(276.54m, samePeriod);
        Assert.Equal(276.54m, nextPeriod);
        Assert.Equal(2.31m, twoPeriodsLater);
        Assert.Equal(2.31m, afterVoid);
    }

    [Fact]
    public void ABonusPaidInJanuaryIsNotAddedToRegularPayFromDecember()
    {
        // 26 CFR 31.3402(g)-1(a)(6)(ii) aggregates a bonus only with regular wages paid within the same calendar year.
        var data = DataWithEmployee(Worker("TX", us: new UsEmployee { W4 = new UsW4 { DependentsAmount = 4000m } }));
        data.Employees[0].PayRate = 39_000m;
        var service = UsTestPayroll.Service();
        var decemberStart = new DateTime(2026, 12, 13);
        decimal JanuaryBonusFederal()
        {
            PayRun bonus = service.CreateDraft(data, new DateTime(2027, 1, 8), decemberStart.AddDays(14), decemberStart.AddDays(27))!;
            bonus.Lines[0].BasePay = 0m;
            bonus.Lines[0].Bonus = 2000m;
            service.Recalculate(data, bonus);
            return bonus.Lines[0].Us!.Taxes.Single(t => t.Code == "federal").Employee;
        }

        PayRun regular = service.CreateDraft(data, new DateTime(2026, 12, 31), decemberStart, decemberStart.AddDays(13))!;
        data.PayRuns.Add(regular);
        service.ApproveAndRecord(data, regular);
        decimal withDecemberPay = JanuaryBonusFederal();
        Assert.NotNull(service.Void(data, regular));
        decimal afterVoid = JanuaryBonusFederal();

        Assert.Equal(afterVoid, withDecemberPay);
    }

    [Fact]
    public void ABonusOnItsOwnCheckGetsDelawareTaxOnTopOfThePeriodsRegularPay()
    {
        // Employer's Guide: 2,000 biweekly is 52,000 - 3,250 = 48,750, and 49,250 with the bonus, both in the 5.55% band: 500 x 5.55% = 27.75.
        var data = DataWithEmployee(Worker("DE"));
        var service = new UsPayrollService(new UsPayrollEngine(), UsTestPayroll.Rates(UsTestEditions.Load("2026-07")));
        PayRun regular = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        data.PayRuns.Add(regular);
        service.ApproveAndRecord(data, regular);

        PayRun bonus = service.CreateDraft(data, regular.PayDate, regular.PeriodStart, regular.PeriodEnd)!;
        bonus.Lines[0].BasePay = 0m;
        bonus.Lines[0].Bonus = 500m;
        service.Recalculate(data, bonus);

        Assert.Equal(27.75m, bonus.Lines[0].Us!.Taxes.Single(t => t.Code == "state:DE").Employee);
    }

    [Fact]
    public void ABonusOnItsOwnCheckIsAddedToThePeriodsStateWagesRatherThanItsFederalWages()
    {
        // DE 44 method B on California wages, which keep the 200 HSA: 2,500 - 219 = 2,281 gives 90.06, less 1,781's 55.58, 34.48.
        var hsa = new UsDeduction { Kind = UsDeductionKind.Hsa, Amount = 200m };
        var data = DataWithEmployee(Worker("CA", us: new UsEmployee { Deductions = [hsa] }));
        var service = new UsPayrollService(new UsPayrollEngine(), UsTestPayroll.Rates(UsTestEditions.Load("2026-07")));
        PayRun regular = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        data.PayRuns.Add(regular);
        service.ApproveAndRecord(data, regular);

        PayRun bonus = service.CreateDraft(data, regular.PayDate, regular.PeriodStart, regular.PeriodEnd)!;
        bonus.Lines[0].BasePay = 0m;
        bonus.Lines[0].Bonus = 500m;
        service.Recalculate(data, bonus);

        Assert.Equal(34.48m, bonus.Lines[0].Us!.Taxes.Single(t => t.Code == "state:CA").Employee);
    }

    #region Review Focus 2: pay dates on edition edges and missing jurisdictions

    [Fact]
    public void June30AndJuly1PickDifferentEditions()
    {
        UsStateRates firstHalfCalifornia = UsEngineTestData.State("CA");
        firstHalfCalifornia.Unemployment.NewEmployerRate = 0.02m;
        var service = UsTestPayroll.Service(UsTestPayroll.Rates(
            UsTestPayroll.Edition("2026-01", firstHalfCalifornia),
            UsTestPayroll.Edition("2026-07", UsEngineTestData.State("CA"))));
        var data = DataWithEmployee();
        var june30 = new DateTime(2026, 6, 30);
        var july1 = new DateTime(2026, 7, 1);

        var june = service.CreateDraft(data, june30, june30.AddDays(-13), june30)!;
        var july = service.CreateDraft(data, july1, july1.AddDays(-13), july1)!;

        Assert.Equal("US-2026-01", june.RateEditionId);
        Assert.Equal("US-2026-07", july.RateEditionId);

        // Unemployment wages keep the 401(k): 2,000 x 2% = 40.00 in the first half's edition, 2,000 x 3% = 60.00 in the second's.
        Assert.Equal(40.00m, june.Lines[0].Us!.Taxes.Single(t => t.Code == "sui:CA").Employer);
        Assert.Equal(60.00m, july.Lines[0].Us!.Taxes.Single(t => t.Code == "sui:CA").Employer);
    }

    [Fact]
    public void CreateDraftIsNullWithNoEditionForThePayDate()
    {
        var service = UsTestPayroll.Service(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07")));
        var data = DataWithEmployee();
        var june30 = new DateTime(2026, 6, 30);

        Assert.Null(service.CreateDraft(data, june30, june30.AddDays(-13), june30));
        Assert.Empty(service.Unsupported(data, june30, null));
    }

    [Fact]
    public void AnEditionWithoutTheWorkStateNamesTheEmployeeAndTheState()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("NJ"));
        data.Employees.Add(Worker("CA", id: "EMP-002", name: "Casey Jones"));

        var unsupported = UsTestPayroll.Service().Unsupported(data, PayDate, null);

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.StateNotInTables, "New Jersey")], unsupported);
    }

    [Fact]
    public void AnEmployeeWithNoWorkStateIsLeftForTheOwnerToFix()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker(""));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.NoWorkState, "")], UsTestPayroll.Service().Unsupported(data, PayDate, null));
    }

    [Fact]
    public void AWorkStateOutsideTheUsIsLeftForTheOwnerToFix()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("on"));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.NotAUsState, "ON")], UsTestPayroll.Service().Unsupported(data, PayDate, null));
    }

    [Fact]
    public void AnEditionWithoutANeededHomeStateNamesIt()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("PA", "NJ", new UsEmployee { HomeStateCertificateFiled = true }));
        UsStateRates pa = UsEngineTestData.State("PA");
        pa.Reciprocity = ["NJ"];
        var service = UsTestPayroll.Service(UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", pa)));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.CantWorkOut, "New Jersey isn't in the US payroll tables for 14 August 2026")],
            service.Unsupported(data, PayDate, null));
    }

    [Fact]
    public void AStateTheAppCannotWorkOutYetNamesIt()
    {
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NJ", 0.02m, implemented: false)));
        var service = new UsPayrollService(engine, UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", UsEngineTestData.State("NJ"))));
        var data = new CompanyData();
        data.Employees.Add(Worker("NJ"));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.CantWorkOut, "New Jersey income tax can't be worked out yet")],
            service.Unsupported(data, PayDate, null));
    }

    [Fact]
    public void UnsupportedLooksOnlyAtTheChosenEmployeesStillOnStaff()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("NJ"));
        data.Employees.Add(Worker("NJ", id: "EMP-002", name: "Ola Berg"));
        data.Employees.Add(Worker("NJ", id: "EMP-003", name: "Ari Moss"));
        data.Employees[2].IsArchived = true;
        var service = UsTestPayroll.Service();

        Assert.Equal([new UsPayRefusal("Ola Berg", UsPayRefusalKind.StateNotInTables, "New Jersey")],
            service.Unsupported(data, PayDate, ["EMP-002", "EMP-003"]));
        Assert.Equal(2, service.Unsupported(data, PayDate, null).Count);
    }

    #endregion

    #region Review Focus 4: retired or renamed local areas

    [Fact]
    public void AnAreaIdMissingFromTheEditionAsksToPickTheirLocalTaxAgain()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("PA", us: new UsEmployee { HomeLocalAreaIds = ["PA-GONE"] }));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.AreaChanged, string.Empty)],
            UsTestPayroll.Service().Unsupported(data, PayDate, null));
    }

    [Fact]
    public void ARetiredAreaIsNamedAndAsksToPickTheirLocalTaxAgain()
    {
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Area("PA-510101")!.Retired = true;
        var data = new CompanyData();
        data.Employees.Add(Worker("PA", us: new UsEmployee { WorkLocalAreaIds = ["PA-510101"] }));

        Assert.Equal([new UsPayRefusal("Nia Park", UsPayRefusalKind.AreaChanged, "Philadelphia")],
            UsTestPayroll.Service(UsTestPayroll.Rates(edition)).Unsupported(data, PayDate, null));
    }

    [Fact]
    public void ACurrentAreaIsSupported()
    {
        var data = new CompanyData();
        data.Employees.Add(Worker("PA", us: new UsEmployee { HomeLocalAreaIds = ["PA-510101"] }));

        Assert.Empty(UsTestPayroll.Service().Unsupported(data, PayDate, null));
    }

    #endregion

    [Fact]
    public void RecalculateGivesTheEngineTheYearToDateTheActiveHeadCountAndLastYearsSocialSecurityWages()
    {
        var data = DataWithEmployee();
        data.Employees.Add(Worker("CA", id: "EMP-002", name: "Ola Berg"));
        data.Employees.Add(Worker("CA", id: "EMP-003", name: "Ari Moss"));
        data.Employees[2].IsArchived = true;
        data.PayRuns.Add(Approved("PR-0001", new DateTime(2025, 12, 19), 50_000m));
        data.PayRuns.Add(Approved("PR-0002", new DateTime(2026, 7, 31), 1_000m));
        var calculator = new RecordingCalculator();

        new UsPayrollService(calculator, UsTestPayroll.Rates()).CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate, ["EMP-001"]);

        UsPayInput input = Assert.Single(calculator.Inputs);
        Assert.Equal("US-2026-07", input.Rates.EditionId);
        Assert.Equal(2, input.CompanyEmployeeCount);
        Assert.Equal(1_000m, input.YearToDate.Gross);
        Assert.Equal(1_000m, input.YearToDate.WagesFor("social-security"));
        Assert.Equal(50_000m, input.PriorYearSocialSecurityWages);
        Assert.Equal(26, input.PayPeriodsPerYear);
    }

    [Fact]
    public void RecalculateNamesTheEmployeeWhosePayTheEngineRefuses()
    {
        var data = DataWithEmployee(Worker("PA", name: "Pat Lee"));
        var service = new UsPayrollService(new BonusRefusingCalculator(), UsTestPayroll.Rates());
        PayRun run = service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;
        run.Lines[0].Bonus = 500m;

        var ex = Assert.Throws<UsPayrollNotSupportedException>(() => service.Recalculate(data, run));

        Assert.Equal("Pat Lee (Pennsylvania can't work out bonuses yet)", ex.Message);
    }

    [Fact]
    public void ARunGivesUpACachedEditionTheEngineTripsOverForTheBuiltInOne()
    {
        using var rates = new CachedRevisionTwo();
        var calculator = new FailsOnRevision(2);
        var data = DataWithEmployee(Worker("TX"));

        PayRun run = new UsPayrollService(calculator, rates.Service).CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate)!;

        Assert.Equal(2000m, run.Lines[0].GrossPay);
        Assert.Equal(1, rates.Service.GetForDate(PayDate)?.Revision);
    }

    [Fact]
    public void TheUnsupportedCheckGivesUpACachedEditionTheEngineTripsOverForTheBuiltInOne()
    {
        using var rates = new CachedRevisionTwo();
        var data = DataWithEmployee(Worker("TX"));

        Assert.Empty(new UsPayrollService(new FailsOnRevision(2), rates.Service).Unsupported(data, PayDate));
        Assert.Equal(1, rates.Service.GetForDate(PayDate)?.Revision);
    }

    [Fact]
    public void ARunThatFailsOnBothCopiesKeepsTheDownloadedEdition()
    {
        using var rates = new CachedRevisionTwo();
        var service = new UsPayrollService(new FailsOnRevision(1, 2), rates.Service);
        var data = DataWithEmployee(Worker("TX"));

        Assert.Throws<InvalidOperationException>(() => service.CreateDraft(data, PayDate, PayDate.AddDays(-13), PayDate));
        Assert.Equal(2, rates.Service.GetForDate(PayDate)?.Revision);
    }

    [Fact]
    public void AnUnsupportedCheckThatFailsOnBothCopiesKeepsTheDownloadedEdition()
    {
        using var rates = new CachedRevisionTwo();
        var data = DataWithEmployee(Worker("TX"));

        Assert.Throws<InvalidOperationException>(() => new UsPayrollService(new FailsOnRevision(1, 2), rates.Service).Unsupported(data, PayDate));
        Assert.Equal(2, rates.Service.GetForDate(PayDate)?.Revision);
    }

    [Fact]
    public void ARunThatFailsOnBothCopiesLogsWhatWentWrongWithTheDownloadedOne()
    {
        using var rates = new CachedRevisionTwo();
        var log = new RecordingErrorLogger();
        var service = new UsPayrollService(new FailsOnRevision(1, 2), rates.Service, log);

        Assert.Throws<InvalidOperationException>(() => service.CreateDraft(DataWithEmployee(Worker("TX")), PayDate, PayDate.AddDays(-13), PayDate));

        Assert.Equal("Revision 2 could not be read.", Assert.Single(log.Errors).Message);
    }

    [Fact]
    public void AnUnsupportedCheckThatFailsOnBothCopiesLogsWhatWentWrongWithTheDownloadedOne()
    {
        using var rates = new CachedRevisionTwo();
        var log = new RecordingErrorLogger();

        Assert.Throws<InvalidOperationException>(() => new UsPayrollService(new FailsOnRevision(1, 2), rates.Service, log).Unsupported(DataWithEmployee(Worker("TX")), PayDate));

        Assert.Equal("Revision 2 could not be read.", Assert.Single(log.Errors).Message);
    }

    [Fact]
    public void ARunThatWorksOnTheBuiltInCopyLogsNothing()
    {
        using var rates = new CachedRevisionTwo();
        var log = new RecordingErrorLogger();

        new UsPayrollService(new FailsOnRevision(2), rates.Service, log).CreateDraft(DataWithEmployee(Worker("TX")), PayDate, PayDate.AddDays(-13), PayDate);

        Assert.Empty(log.Errors);
    }

    private sealed class RecordingErrorLogger : IErrorLogger
    {
        public List<Exception> Errors { get; } = [];
        public void LogError(Exception exception, ErrorCategory category, string? context = null, string callerFile = "", int callerLine = 0, string callerMember = "") => Errors.Add(exception);
        public void LogError(string message, ErrorCategory category, string? context = null, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") { }
        public void LogWarning(string message, string? context = null, ErrorCategory category = ErrorCategory.Unknown, string? code = null, string callerFile = "", int callerLine = 0, string callerMember = "") { }
        public void LogInfo(string message) { }
        public void LogDebug(string message) { }
        public IReadOnlyList<ErrorLogEntry> GetRecentErrors(int count = 50) => [];
        public event EventHandler<ErrorLogEntry>? ErrorLogged { add { } remove { } }
    }

    /// <summary>The repo's 2026-07 edition built in at revision 1 and cached at revision 2.</summary>
    private sealed class CachedRevisionTwo : IDisposable
    {
        private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-us-fallback-" + Guid.NewGuid().ToString("N"));

        public CachedRevisionTwo()
        {
            byte[] bytes = UsRateFile.Write(UsTestEditions.Load("2026-07"));
            UsPayrollRateTable embedded = UsRateFile.Read(new MemoryStream(bytes))!;
            embedded.Revision = 1;
            UsPayrollRateTable cached = UsRateFile.Read(new MemoryStream(bytes))!;
            cached.Revision = 2;
            Directory.CreateDirectory(Path.Combine(_cache, "PayrollUs"));
            File.WriteAllBytes(Path.Combine(_cache, "PayrollUs", "2026-07.json.gz"), UsRateFile.Write(cached));
            Service = new UsPayrollRateService(new UsCachePlatformService(_cache), UsRateTestData.Embedded(embedded));
        }

        public UsPayrollRateService Service { get; }

        public void Dispose() => Directory.Delete(_cache, recursive: true);
    }

    private sealed class FailsOnRevision(params int[] revisions) : IUsPayrollCalculator
    {
        public UsPayResult Calculate(UsPayInput input) =>
            revisions.Contains(input.Rates.Revision)
                ? throw new InvalidOperationException($"Revision {input.Rates.Revision} could not be read.")
                : new UsPayResult(input.Amounts.BasePay, [], [], 0m, input.Amounts.BasePay, 0m, 0m);
    }

    private static PayRun Approved(string id, DateTime payDate, decimal wages) => new()
    {
        Id = id,
        PayDate = payDate,
        Status = PayRunStatus.Approved,
        Lines =
        [
            new PayRunLine
            {
                EmployeeId = "EMP-001",
                GrossPay = wages,
                Us = new UsPayLine { Taxes = [new UsTaxLine { Code = "social-security", TaxableWages = wages }] },
            },
        ],
    };

    private sealed class RecordingCalculator : IUsPayrollCalculator
    {
        public List<UsPayInput> Inputs { get; } = [];

        public UsPayResult Calculate(UsPayInput input)
        {
            Inputs.Add(input);
            return new UsPayResult(input.Amounts.BasePay, [], [], 0m, input.Amounts.BasePay, 0m, 0m);
        }
    }
}
