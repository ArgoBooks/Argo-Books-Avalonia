using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values come from Utah Pub 14 (Rev. 04/26) examples 1 to 6 and from hand arithmetic on its Schedules 1 to 8.
// Each line of a schedule rounds to whole dollars: line 2 = wages x 4.45%, line 5 = (wages - threshold) x 1.3%, line 7 = line 2 - (allowance - line 5), none below 0.
public class UtWithholdingTests
{
    private static readonly DateTime Date = new(2026, 7, 15);

    private static UsStateRates Rates(string fileId = "2026-07") => UsTestEditions.Load(fileId).StateFor("UT", Date)!;

    private static decimal Withhold(decimal wages, int periods, UsFilingStatus status, decimal supplemental = 0m, UsStateForm? form = null) =>
        new UtWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), wages, supplemental, periods, Date, form ?? new UsStateForm(),
            new UsW4 { FilingStatus = status }, 0m, 0m, 0m, 0m, true, "UT"));

    private const UsFilingStatus Single = UsFilingStatus.SingleOrMarriedSeparately;
    private const UsFilingStatus Married = UsFilingStatus.MarriedJointly;

    [Fact]
    public void IsImplementedWithNoFormFields()
    {
        var ut = new UtWithholding();
        Assert.True(ut.IsImplemented);
        Assert.Equal("UT", ut.State);
        Assert.Empty(ut.FormFields);
    }

    #region Worked examples in Pub 14

    [Theory]
    [InlineData(400, 52, false, 12)]    // Example 1, Schedule 1 weekly single
    [InlineData(2600, 26, false, 116)]  // Example 2, Schedule 2 biweekly single
    [InlineData(1200, 24, true, 18)]    // Example 3, Schedule 3 semimonthly married
    [InlineData(7800, 12, true, 347)]   // Example 4, Schedule 4 monthly married
    [InlineData(9000, 4, false, 367)]   // Example 5, Schedule 5 quarterly single (400.5 rounds up to 401)
    [InlineData(175, 260, true, 5)]     // Example 6, Schedule 8 daily married
    public void GuideExamples(decimal wages, int periods, bool married, decimal expected) =>
        Assert.Equal(expected, Withhold(wages, periods, married ? Married : Single));

    #endregion

    #region Hand-worked schedule cases

    [Fact]
    public void WeeklyMarried1000_Schedule1() =>
        // 1,000 x 4.45% = 44.5 -> 45; (1,000 - 360) x 1.3% = 8.32 -> 8; 19 - 8 = 11; 45 - 11 = 34.
        Assert.Equal(34m, Withhold(1000m, 52, Married));

    [Fact]
    public void BiweeklyMarried3000_Schedule2() =>
        // 133.5 -> 134; (3,000 - 719) x 1.3% = 29.653 -> 30; 37 - 30 = 7; 134 - 7 = 127.
        Assert.Equal(127m, Withhold(3000m, 26, Married));

    [Fact]
    public void MonthlySingle5000_AllowanceFullyPhasedOut_Schedule4() =>
        // 222.5 -> 223; (5,000 - 779) x 1.3% = 54.873 -> 55; 40 - 55 below 0 -> 0; 223.
        Assert.Equal(223m, Withhold(5000m, 12, Single));

    [Fact]
    public void WageTooLowToWithhold_WeeklySingle150_Schedule1() =>
        // 6.675 -> 7; wages under 180 so line 5 is 0; 9 - 0 = 9; 7 - 9 below 0 -> 0.
        Assert.Equal(0m, Withhold(150m, 52, Single));

    [Fact]
    public void AllowanceReducesTax_WeeklySingle300_Schedule1() =>
        // 13.35 -> 13; (300 - 180) x 1.3% = 1.56 -> 2; 9 - 2 = 7; 13 - 7 = 6.
        Assert.Equal(6m, Withhold(300m, 52, Single));

    [Fact]
    public void SemimonthlySingle2000_Schedule3() =>
        // 89; (2,000 - 390) x 1.3% = 20.93 -> 21; 20 - 21 below 0 -> 0; 89.
        Assert.Equal(89m, Withhold(2000m, 24, Single));

    [Fact]
    public void AnnualMarried60000_Schedule7() =>
        // 2,670; (60,000 - 18,696) x 1.3% = 536.952 -> 537; 970 - 537 = 433; 2,670 - 433 = 2,237.
        Assert.Equal(2237m, Withhold(60000m, 1, Married));

    [Fact]
    public void HeadOfHouseholdUsesSingleColumn_MonthlyHoH3000() =>
        // Pub 14 table note: head of household uses Single. 133.5 -> 134; (3,000 - 779) x 1.3% = 28.873 -> 29; 40 - 29 = 11; 134 - 11 = 123.
        Assert.Equal(123m, Withhold(3000m, 12, UsFilingStatus.HeadOfHousehold));

    [Fact]
    public void TopBracketWage_MonthlySingle1000000_Schedule4() =>
        // 1,000,000 x 4.45% = 44,500; the allowance is gone; 44,500.
        Assert.Equal(44500m, Withhold(1_000_000m, 12, Single));

    [Fact]
    public void QuarterlyMarried12000_Schedule5() =>
        // 534; (12,000 - 4,674) x 1.3% = 95.238 -> 95; 243 - 95 = 148; 534 - 148 = 386.
        Assert.Equal(386m, Withhold(12000m, 4, Married));

    [Fact]
    public void SemiannualSingle20000_Schedule6() =>
        // 890; (20,000 - 4,674) x 1.3% = 199.238 -> 199; 243 - 199 = 44; 890 - 44 = 846.
        Assert.Equal(846m, Withhold(20000m, 2, Single));

    [Fact]
    public void SupplementalPayIsAddedToThePeriodsWages_BiweeklySingle()
    {
        // 2,000 regular + 1,000 bonus is 3,000: 133.5 -> 134; (3,000 - 360) x 1.3% = 34.32 -> 34; 19 - 34 below 0 -> 0; 134.
        Assert.Equal(134m, Withhold(2000m, 26, Single, supplemental: 1000m));
    }

    [Fact]
    public void WagesWithCentsAreUsedAsGiven_WeeklySingle400_40()
    {
        // 17.8178 -> 18; (400.40 - 180) x 1.3% = 2.8652 -> 3; 9 - 3 = 6; 18 - 6 = 12.
        Assert.Equal(12m, Withhold(400.40m, 52, Single));
    }

    [Fact]
    public void ZeroWagesWithholdNothing() => Assert.Equal(0m, Withhold(0m, 26, Single));

    [Fact]
    public void AnOddPayPeriodCountIsAnnualizedOnSchedule7()
    {
        // 10 pays a year is not in Pub 14: 5,000 x 10 = 50,000; 2,225; (50,000 - 9,348) x 1.3% = 528.476 -> 528; 485 - 528 below 0 -> 0; 2,225 / 10 = 222.50.
        Assert.Equal(222.50m, Withhold(5000m, 10, Single));
    }

    #endregion

    #region Rate files

    [Theory]
    [InlineData("2026-07", 50700, false)]
    [InlineData("2027-01", 52700, true)]
    public void StateFile_HoldsUtahsFigures(string fileId, decimal wageBase, bool carriedForward)
    {
        UsStateRates ut = UsTestEditions.Load(fileId).StateFor("UT", fileId == "2026-07" ? Date : new DateTime(2027, 1, 15))!;
        Assert.True(ut.HasIncomeTax);
        Assert.True(ut.UsesFederalW4);
        Assert.Equal(carriedForward, ut.CarriedForward);
        Assert.Equal(wageBase, ut.Unemployment.WageBase);
        Assert.Equal(0m, ut.Unemployment.EmployeeRate);
        Assert.Equal("lastDayOfMonthAfterQuarter", ut.Unemployment.Due.Rule);
        Assert.Equal(20, ut.NewHire.Days);
        Assert.Empty(ut.Programs);
        Assert.Empty(ut.Reciprocity);
        Assert.True(ut.ResidentCredit);
        Assert.Equal(3, ut.Deposits.Count);
        Assert.NotEmpty(ut.Sources);
    }

    [Fact]
    public void ThePay2027FileWithholdsByTheSameSchedules()
    {
        UsStateRates ut = UsTestEditions.Load("2027-01").StateFor("UT", new DateTime(2027, 1, 15))!;
        decimal tax = new UtWithholding().Withhold(new UsStateWithholdingInput(
            ut, 2600m, 0m, 26, new DateTime(2027, 1, 15), new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "UT"));
        Assert.Equal(116m, tax);
    }

    #endregion

    #region Through the engine

    [Fact]
    public void Engine_UtahLines_StateIncomeTaxUnemploymentCrossingTheBase()
    {
        // Biweekly single 2,600 is Example 2: 116. Earlier this year 50,000 of the 50,700 base: 700 taxable x 1% new employer rate = 7.00. Utah has no programs and no employee unemployment tax.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("UT");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:UT", TaxableWages = 50000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);

        UsPayResult result = new UsPayrollEngine().Calculate(
            Input(employee, rates, 2600m, yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:UT");
        Assert.Equal(116m, state.Employee);
        Assert.Equal(2600m, state.TaxableWages);
        Assert.Equal("state:UT", state.AgencyId);
        Assert.Equal("Utah State Tax Commission", state.AgencyName);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:UT");
        Assert.Equal(700m, sui.TaxableWages);
        Assert.Equal(7.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal("sui:UT", sui.AgencyId);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void Engine_UtahResidentWorkingInAStateThatWithholds_OwesOnlyTheExcessOverIt()
    {
        // Delaware (made up at 2%) withholds 2,600 x 2% = 52.00; Utah's 116 less 52.00 leaves 64.00.
        UsPayrollRateTable rates = RatesWith(State("DE"));
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.02m), new UtWithholding()));
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "UT" }] };

        UsPayResult result = engine.Calculate(Input(Employee("DE", "UT"), rates, 2600m, setup: setup));

        Assert.Equal(52.00m, Assert.Single(result.Taxes, t => t.Code == "state:DE").Employee);
        Assert.Equal(64.00m, Assert.Single(result.Taxes, t => t.Code == "state:UT").Employee);
    }

    [Fact]
    public void Engine_UtahResidentWorkingInAStateWithoutIncomeTax_OwesTheFullUtahTax()
    {
        UsPayrollRateTable rates = RatesWith(State("NV", hasIncomeTax: false));
        var engine = new UsPayrollEngine(new FakeStates(new UtWithholding()));
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "UT" }] };

        UsPayResult result = engine.Calculate(Input(Employee("NV", "UT"), rates, 2600m, setup: setup));

        Assert.Equal(116m, Assert.Single(result.Taxes, t => t.Code == "state:UT").Employee);
    }

    [Fact]
    public void Engine_UtahResidentWithoutAUtahAccount_StillOwesTheExcessOverTheWorkState()
    {
        // As above with no Utah row in setup: 116 less Delaware's 52.00 = 64.00.
        UsPayrollRateTable rates = RatesWith(State("DE"));
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.02m), new UtWithholding()));

        UsPayResult result = engine.Calculate(Input(Employee("DE", "UT"), rates, 2600m));

        Assert.Equal(64.00m, Assert.Single(result.Taxes, t => t.Code == "state:UT").Employee);
    }

    private static UsPayrollRateTable RatesWith(UsStateRates work)
    {
        UsPayrollRateTable table = Edition(work);
        table.States["UT"] = [UsTestEditions.Load("2026-07").StateFor("UT", Date)!];
        return table;
    }

    [Fact]
    public void Engine_AdditionalWithholdingIsAddedAndExemptWithholdsNothing()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee extra = Employee("UT", us: new UsEmployee { StateForm = new UsStateForm { AdditionalWithholding = 5m } });
        UsTaxLine added = Assert.Single(new UsPayrollEngine().Calculate(Input(extra, rates, 2600m)).Taxes, t => t.Code == "state:UT");
        Assert.Equal(121m, added.Employee);

        Employee exempt = Employee("UT", us: new UsEmployee { StateForm = new UsStateForm { Exempt = true } });
        UsTaxLine none = Assert.Single(new UsPayrollEngine().Calculate(Input(exempt, rates, 2600m)).Taxes, t => t.Code == "state:UT");
        Assert.Equal(0m, none.Employee);
    }

    [Fact]
    public void Engine_ExemptFederalW4WithholdsNoUtahTax()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee exempt = Employee("UT", us: new UsEmployee { W4 = new UsW4 { Exempt = true } });
        UsPayResult result = new UsPayrollEngine().Calculate(Input(exempt, rates, 2600m, bonus: 500m));
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "state:UT").Employee);
    }

    #endregion
}
