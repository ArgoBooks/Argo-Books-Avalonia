using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values come from the North Dakota 2026 Income Tax Withholding Rates and Instructions (28216 12/2025) and hand arithmetic on its tables.
// Forms W-4 for 2020 and after: line 3 = wages x periods, line 4 = annual table tax, line 5 = line 4 / periods rounded to the nearest dollar.
// Forms W-4 before 2020: wages less allowances x the period's allowance amount, then the period's table, rounded to the nearest dollar.
public class NdWithholdingTests
{
    private static readonly DateTime Date = new(2026, 7, 15);

    private const UsFilingStatus Single = UsFilingStatus.SingleOrMarriedSeparately;
    private const UsFilingStatus Married = UsFilingStatus.MarriedJointly;
    private const UsFilingStatus Head = UsFilingStatus.HeadOfHousehold;

    private static UsStateRates Rates(string fileId = "2026-07") => UsTestEditions.Load(fileId).StateFor("ND", Date)!;

    private static decimal Withhold(decimal wages, int periods, UsFilingStatus status, decimal supplemental = 0m,
        UsW4Version version = UsW4Version.Form2020OrLater, int allowances = 0) =>
        new NdWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), wages, supplemental, periods, Date, new UsStateForm(),
            new UsW4 { FilingStatus = status, Version = version, Allowances = allowances }, 0m, 0m, 0m, 0m, true, "ND"));

    private static decimal Old(decimal wages, int periods, UsFilingStatus status, int allowances, decimal supplemental = 0m) =>
        Withhold(wages, periods, status, supplemental, UsW4Version.Before2020, allowances);

    [Fact]
    public void IsImplementedWithNoFormFields()
    {
        var nd = new NdWithholding();
        Assert.True(nd.IsImplemented);
        Assert.Equal("ND", nd.State);
        Assert.Empty(nd.FormFields);
    }

    #region Worked examples in the guide

    [Fact]
    public void Example_W4Before2020_WeeklySingleTwoAllowances1800() =>
        // Page 2 example: 1,800.00 - 2 x 97.00 = 1,606.00; Table 1 single: (1,606 - 1,108) x 1.95% = 9.711 -> 10.
        Assert.Equal(10m, Old(1800m, 52, Single, 2));

    [Fact]
    public void Example_W4For2020_WeeklySingle1800_UsesTheTableNotTheStaleExampleLine()
    {
        // Page 46 example prints line 4 as 734.00 (14), which the annual single table does not give:
        // 93,600 - 57,625 = 35,975 x 1.95% = 701.5125; / 52 = 13.49 -> 13.
        Assert.Equal(13m, Withhold(1800m, 52, Single));
    }

    [Fact]
    public void Example_SupplementalOption1_Bonus1000Is1_5Percent() =>
        // Page 57 example 1: a 1,000 bonus withholds 1,000 x 1.50% = 15.00.
        Assert.Equal(15.00m, Withhold(0m, 12, Single, supplemental: 1000m));

    #endregion

    #region Forms W-4 for 2020 and after, hand-worked

    [Fact]
    public void BiweeklyMarried4000_AnnualMarriedTable() =>
        // 104,000 - 57,500 = 46,500 x 1.95% = 906.75; / 26 = 34.875 -> 35.
        Assert.Equal(35m, Withhold(4000m, 26, Married));

    [Fact]
    public void WageTooLowToWithhold_BiweeklySingle2000() =>
        // 52,000 is under 57,625: 0.
        Assert.Equal(0m, Withhold(2000m, 26, Single));

    [Fact]
    public void WageTooLowToWithhold_SemimonthlyHeadOfHousehold3000() =>
        // 72,000 is under the head of household 78,475: 0.
        Assert.Equal(0m, Withhold(3000m, 24, Head));

    [Fact]
    public void MonthlySingle10000() =>
        // 120,000 - 57,625 = 62,375 x 1.95% = 1,216.3125; / 12 = 101.36 -> 101.
        Assert.Equal(101m, Withhold(10000m, 12, Single));

    [Fact]
    public void HeadOfHouseholdUsesItsOwnTable_MonthlyHoH10000() =>
        // 120,000 - 78,475 = 41,525 x 1.95% = 809.7375; / 12 = 67.478 -> 67.
        Assert.Equal(67m, Withhold(10000m, 12, Head));

    [Fact]
    public void TopBracket_MonthlySingle30000() =>
        // 360,000: 3,916.09 + (360,000 - 258,450) x 2.5% = 3,916.09 + 2,538.75 = 6,454.84; / 12 = 537.9 -> 538.
        Assert.Equal(538m, Withhold(30000m, 12, Single));

    [Fact]
    public void TopBracket_WeeklyHeadOfHousehold6000() =>
        // 312,000: 4,118.40 + (312,000 - 289,675) x 2.5% = 4,118.40 + 558.125 = 4,676.525; / 52 = 89.93 -> 90.
        Assert.Equal(90m, Withhold(6000m, 52, Head));

    [Fact]
    public void TopBracket_BiweeklyMarried7000() =>
        // 182,000: 2,164.99 + (182,000 - 168,525) x 2.5% = 2,164.99 + 336.875 = 2,501.865; / 26 = 96.2 -> 96.
        Assert.Equal(96m, Withhold(7000m, 26, Married));

    [Fact]
    public void QuarterlySingle20000() =>
        // 80,000 - 57,625 = 22,375 x 1.95% = 436.3125; / 4 = 109.08 -> 109.
        Assert.Equal(109m, Withhold(20000m, 4, Single));

    [Fact]
    public void SemiannualMarried80000() =>
        // 160,000 - 57,500 = 102,500 x 1.95% = 1,998.75; / 2 = 999.375 -> 999.
        Assert.Equal(999m, Withhold(80000m, 2, Married));

    [Fact]
    public void AnnualSingle100000() =>
        // 100,000 - 57,625 = 42,375 x 1.95% = 826.3125 -> 826.
        Assert.Equal(826m, Withhold(100000m, 1, Single));

    [Fact]
    public void DailySingle300() =>
        // 78,000 - 57,625 = 20,375 x 1.95% = 397.3125; / 260 = 1.53 -> 2.
        Assert.Equal(2m, Withhold(300m, 260, Single));

    [Fact]
    public void AnOddPayPeriodCountUsesTheWorksheetsLine2_TenPaysSingle6000() =>
        // 60,000 - 57,625 = 2,375 x 1.95% = 46.3125; / 10 = 4.63 -> 5.
        Assert.Equal(5m, Withhold(6000m, 10, Single));

    [Fact]
    public void SupplementalPayIsWithheldAtAFlatRateOnTopOfTheRegularTax_BiweeklySingle()
    {
        // Regular 2,600: 67,600 - 57,625 = 9,975 x 1.95% = 194.5125; / 26 = 7.48 -> 7. Bonus 1,000 x 1.5% = 15.00. Total 22.00.
        Assert.Equal(22.00m, Withhold(2600m, 26, Single, supplemental: 1000m));
    }

    [Fact]
    public void SupplementalCentsAreKept_Bonus333_33() =>
        // 333.33 x 1.5% = 4.99995 -> 5.00.
        Assert.Equal(5.00m, Withhold(0m, 26, Single, supplemental: 333.33m));

    [Fact]
    public void ZeroWagesWithholdNothing() => Assert.Equal(0m, Withhold(0m, 26, Single));

    [Fact]
    public void TheW4ExtraFieldsAreNotUsed_MultipleJobsAndDependentsLeaveTheTaxAsIs()
    {
        var w4 = new UsW4 { FilingStatus = Single, MultipleJobs = true, DependentsAmount = 4000m, OtherIncome = 1000m, Deductions = 500m };
        decimal tax = new NdWithholding().Withhold(new UsStateWithholdingInput(
            Rates(), 4000m, 0m, 26, Date, new UsStateForm(), w4, 0m, 0m, 0m, 0m, true, "ND"));
        // The guide's worksheet starts from the pay period's taxable wages: 104,000 - 57,625 = 46,375 x 1.95% = 904.3125; / 26 = 34.78 -> 35.
        Assert.Equal(35m, tax);
    }

    #endregion

    #region Forms W-4 before 2020, hand-worked

    [Fact]
    public void Before2020_MarriedBiweeklyThreeAllowances5000() =>
        // 5,000 - 3 x 194 = 4,418; Table 2 married: (4,418 - 2,212) x 1.95% = 43.017 -> 43.
        Assert.Equal(43m, Old(5000m, 26, Married, 3));

    [Fact]
    public void Before2020_TopBracket_MonthlySingleOneAllowance30000() =>
        // 30,000 - 420 = 29,580; Table 4 single: 326.35 + (29,580 - 21,538) x 2.5% = 326.35 + 201.05 = 527.40 -> 527.
        Assert.Equal(527m, Old(30000m, 12, Single, 1));

    [Fact]
    public void Before2020_WageTooLowToWithhold_WeeklySingleOneAllowance1100() =>
        // 1,100 - 97 = 1,003 is not over 1,108: 0.
        Assert.Equal(0m, Old(1100m, 52, Single, 1));

    [Fact]
    public void Before2020_HeadOfHouseholdUsesTheSingleTable_SemimonthlyNoAllowances5000() =>
        // Table 3 single: (5,000 - 2,401) x 1.95% = 50.68 -> 51.
        Assert.Equal(51m, Old(5000m, 24, Head, 0));

    [Fact]
    public void Before2020_QuarterlyMarriedOneAllowance50000() =>
        // 50,000 - 1,268 = 48,732; Table 5 married: 541.24 + (48,732 - 42,131) x 2.5% = 541.24 + 165.025 = 706.265 -> 706.
        Assert.Equal(706m, Old(50000m, 4, Married, 1));

    [Fact]
    public void Before2020_SemiannualSingleTwoAllowances40000() =>
        // 40,000 - 2 x 2,525 = 34,950; Table 6 single: (34,950 - 28,813) x 1.95% = 119.67 -> 120.
        Assert.Equal(120m, Old(40000m, 2, Single, 2));

    [Fact]
    public void Before2020_AnnualMarriedNoAllowances200000() =>
        // Table 7 married: 2,164.99 + (200,000 - 168,525) x 2.5% = 2,164.99 + 786.875 = 2,951.865 -> 2,952.
        Assert.Equal(2952m, Old(200000m, 1, Married, 0));

    [Fact]
    public void Before2020_DailySingleTwoAllowances300() =>
        // 300 - 2 x 19 = 262; Table 8 single: (262 - 222) x 1.95% = 0.78 -> 1.
        Assert.Equal(1m, Old(300m, 260, Single, 2));

    [Fact]
    public void Before2020_AnOddPayPeriodCountIsWorkedOnTheAnnualTable_TenPaysTwoAllowances8000() =>
        // 80,000 - 2 x 5,050 = 69,900; (69,900 - 57,625) x 1.95% = 239.3625; / 10 = 23.94 -> 24.
        Assert.Equal(24m, Old(8000m, 10, Single, 2));

    [Fact]
    public void Before2020_SupplementalIsFlatOnTopOfTheRegularTax_WeeklySingleOneAllowance() =>
        // Regular 1,800: 1,703 - 1,108 = 595 x 1.95% = 11.6025 -> 12. Bonus 1,000 x 1.5% = 15.00. Total 27.00.
        Assert.Equal(27.00m, Old(1800m, 52, Single, 1, supplemental: 1000m));

    #endregion

    #region Rate files

    [Theory]
    [InlineData("2026-07", false)]
    [InlineData("2027-01", true)]
    public void StateFile_HoldsNorthDakotasFigures(string fileId, bool carriedForward)
    {
        UsStateRates nd = UsTestEditions.Load(fileId).StateFor("ND", fileId == "2026-07" ? Date : new DateTime(2027, 1, 15))!;
        Assert.True(nd.HasIncomeTax);
        Assert.True(nd.UsesFederalW4);
        Assert.Equal(carriedForward, nd.CarriedForward);
        Assert.Equal(46600m, nd.Unemployment.WageBase);
        Assert.Equal(0.01m, nd.Unemployment.NewEmployerRate);
        Assert.Equal(0m, nd.Unemployment.EmployeeRate);
        Assert.Equal("lastDayOfMonthAfterQuarter", nd.Unemployment.Due.Rule);
        Assert.Equal(20, nd.NewHire.Days);
        Assert.Equal("https://childsupport.dhs.nd.gov/employers/new-hire-reporting", nd.NewHire.Url);
        Assert.Empty(nd.Programs);
        Assert.Equal(["MN", "MT"], nd.Reciprocity);
        Assert.False(nd.ResidentCredit);
        Assert.Equal("state:ND", nd.WithholdingAgency.Id);
        Assert.Equal("sui:ND", nd.UnemploymentAgency.Id);
        Assert.Equal(2, nd.Deposits.Count);
        Assert.Equal("lastDayOfMonthAfterQuarter", nd.Deposits.Single(d => d.Frequency == UsDepositFrequency.Quarterly).Due.Rule);
        UsDueRule annual = nd.Deposits.Single(d => d.Frequency == UsDepositFrequency.Annually).Due;
        Assert.Equal("annual", annual.Rule);
        Assert.Equal(1, annual.Month);
        Assert.Equal(31, annual.Day);
        Assert.NotEmpty(nd.Sources);
    }

    [Fact]
    public void The2027FileWithholdsByTheSameTables()
    {
        UsStateRates nd = UsTestEditions.Load("2027-01").StateFor("ND", new DateTime(2027, 1, 15))!;
        decimal tax = new NdWithholding().Withhold(new UsStateWithholdingInput(
            nd, 4000m, 0m, 26, new DateTime(2027, 1, 15), new UsStateForm(),
            new UsW4 { FilingStatus = Married }, 0m, 0m, 0m, 0m, true, "ND"));
        Assert.Equal(35m, tax);
    }

    #endregion

    #region Through the engine

    [Fact]
    public void Engine_NorthDakotaLines_StateIncomeTaxUnemploymentCrossingTheBase()
    {
        // Biweekly single 2,600: 7 (see the supplemental case). Earlier this year 46,000 of the 46,600 base: 600 taxable x 1% new employer rate = 6.00. No programs and no employee unemployment tax.
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee employee = Employee("ND");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:ND", TaxableWages = 46000m, Withheld = 0m }],
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);

        UsPayResult result = new UsPayrollEngine().Calculate(
            Input(employee, rates, 2600m, yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:ND");
        Assert.Equal(7m, state.Employee);
        Assert.Equal(2600m, state.TaxableWages);
        Assert.Equal("state:ND", state.AgencyId);
        Assert.Equal("North Dakota Office of State Tax Commissioner", state.AgencyName);

        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:ND");
        Assert.Equal(600m, sui.TaxableWages);
        Assert.Equal(6.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal("sui:ND", sui.AgencyId);

        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    [Fact]
    public void Engine_AdditionalWithholdingIsAddedAndExemptWithholdsNothing()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee extra = Employee("ND", us: new UsEmployee { StateForm = new UsStateForm { AdditionalWithholding = 5m } });
        Assert.Equal(12m, Assert.Single(new UsPayrollEngine().Calculate(Input(extra, rates, 2600m)).Taxes, t => t.Code == "state:ND").Employee);

        Employee exempt = Employee("ND", us: new UsEmployee { StateForm = new UsStateForm { Exempt = true } });
        Assert.Equal(0m, Assert.Single(new UsPayrollEngine().Calculate(Input(exempt, rates, 2600m)).Taxes, t => t.Code == "state:ND").Employee);
    }

    [Fact]
    public void Engine_ExemptFederalW4WithholdsNoNorthDakotaTax()
    {
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");
        Employee exempt = Employee("ND", us: new UsEmployee { W4 = new UsW4 { Exempt = true } });
        UsPayResult result = new UsPayrollEngine().Calculate(Input(exempt, rates, 2600m, bonus: 500m));
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "state:ND").Employee);
    }

    #endregion
}
