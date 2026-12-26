using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values come from the NJ-WT guide (Sept 2025) page 25 examples and the NJ-W4 rate tables, worked by hand; the arithmetic is in each case's comment.
public class NjWithholdingTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);
    private static readonly UsStateRates Rates = UsTestEditions.Load("2026-07").StateFor("NJ", PayDate)!;
    private static readonly NjWithholding Nj = new();

    private static decimal Withhold(int periods, decimal wages, string status = "single", int allowances = 0, string letter = "", decimal bonus = 0m)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        if (letter.Length > 0)
        {
            form.Fields["rateTable"] = letter;
        }

        return Nj.Withhold(new UsStateWithholdingInput(Rates, wages, bonus, periods, PayDate, form, new UsW4(), 0m, 0m, 0m, 0m, true, "NJ"));
    }

    [Fact]
    public void IsImplementedAndNamesItsCertificateFields()
    {
        Assert.True(Nj.IsImplemented);
        Assert.Equal("NJ", Nj.State);
        Assert.Equal([UsStateForm.FilingStatusKey, "rateTable", UsStateForm.AllowancesKey], Nj.FormFields.Select(f => f.Key));
        Assert.Equal(["single", "marriedJoint", "marriedSeparate", "headOfHousehold", "qualifyingWidow"],
            Nj.FormFields[0].Options!.Select(o => o.Key));
        Assert.Equal(["none", "A", "B", "C", "D", "E"], Nj.FormFields[1].Options!.Select(o => o.Key));
    }

    #region Worked examples on page 25 of NJ-WT

    [Theory]
    // Rate A, weekly, 1 allowance: (300 - 19.20) = 280.80 x 1.5% = 4.212.
    [InlineData(300, 1, "single", 4.21)]
    // Rate A, 700 - 19.20 = 680.80 in 673-769: 11.54 + 3.9% x 7.80 = 11.84.
    [InlineData(700, 1, "single", 11.84)]
    // Rate B, 3 allowances: 375 - 57.60 = 317.40 x 1.5% = 4.761.
    [InlineData(375, 3, "marriedJoint", 4.76)]
    public void GuideExamplesThatMatchTheCurrentWeeklyTable(decimal wages, int allowances, string status, double expected)
    {
        Assert.Equal(Math.Round((decimal)expected, 2), Withhold(52, wages, status, allowances));
    }

    [Theory]
    // The guide prints 40.40 from the older 15.28 base; the current NJ-W4 table, 1,200 - 19.20 = 1,180.80 over 769: 15.29 + 6.1% x 411.80 = 40.4098.
    [InlineData(1200, 1, "single", 40.41)]
    // The guide prints 15.93; the current table, 950 - 57.60 = 892.40 over 385: 5.77 + 2.0% x 507.40 = 15.918.
    [InlineData(950, 3, "marriedJoint", 15.92)]
    // The guide prints 27.60; the current table, 1,400 - 57.60 = 1,342.40 over 962: 17.31 + 2.7% x 380.40 = 27.5808.
    [InlineData(1400, 3, "marriedJoint", 27.58)]
    public void GuideExamplesWhereTheCurrentTableMovesTheFigureByACent(decimal wages, int allowances, string status, double expected)
    {
        Assert.Equal(Math.Round((decimal)expected, 2), Withhold(52, wages, status, allowances));
    }

    #endregion

    #region Hand-worked cases

    [Fact]
    public void BiweeklySingle_RateA_AnnualizesAfterTheAllowance()
    {
        // 2,000 - 38.40 = 1,961.60 x 26 = 51,001.60; A 40,000-75,000: 795 + 6.1% x 11,001.60 = 1,466.0976; / 26 = 56.388.
        Assert.Equal(56.39m, Withhold(26, 2000m, "single", 1));
    }

    [Fact]
    public void SemimonthlyMarried_RateBWithNoLetter()
    {
        // 3,000 - 2 x 41.60 = 2,916.80 x 24 = 70,003.20; B 70,000-80,000: 1,440 + 3.9% x 3.20 = 1,440.1248; / 24 = 60.005.
        Assert.Equal(60.01m, Withhold(24, 3000m, "marriedJoint", 2));
    }

    [Fact]
    public void MonthlyWageCoveredByAllowances_WithholdsNothing()
    {
        // 500 - 10 x 83.30 is below zero.
        Assert.Equal(0m, Withhold(12, 500m, "single", 10));
    }

    [Fact]
    public void MonthlyTopBracket_RateA()
    {
        // 100,000 x 12 = 1,200,000; A over 1,000,000: 82,180 + 11.8% x 200,000 = 105,780; / 12 = 8,815.00.
        Assert.Equal(8815.00m, Withhold(12, 100000m, "single"));
    }

    [Fact]
    public void WeeklyTopBracket_RateAUsesTheWeeklyTable()
    {
        // Weekly A over 19,231: 1,580.38 + 11.8% x (20,000 - 19,231) = 1,580.38 + 90.742 = 1,671.122.
        Assert.Equal(1671.12m, Withhold(52, 20000m, "single"));
    }

    [Fact]
    public void ChosenWageChartLetterOverridesTheFilingStatus()
    {
        // Married, Rate C: 1,500 x 26 = 39,000; C 20,000-40,000: 300 + 2.3% x 19,000 = 737; / 26 = 28.346.
        Assert.Equal(28.35m, Withhold(26, 1500m, "marriedJoint", 0, "C"));
    }

    [Fact]
    public void SingleWithALetterUsesThatLetter_WeeklyRateC()
    {
        // Weekly C 962-1,154: 20.00 + 3.5% x (1,000 - 962) = 21.33.
        Assert.Equal(21.33m, Withhold(52, 1000m, "single", 0, "C"));
    }

    [Fact]
    public void AnnualRateD_TwoAllowances()
    {
        // 60,000 - 2 x 1,000 = 58,000; D 50,000-60,000: 1,180 + 4.3% x 8,000 = 1,524.
        Assert.Equal(1524.00m, Withhold(1, 60000m, "headOfHousehold", 2, "D"));
    }

    [Fact]
    public void QuarterlyRateE_OneAllowance()
    {
        // 20,000 - 250 = 19,750 x 4 = 79,000; E 35,000-100,000: 600 + 5.8% x 44,000 = 3,152; / 4 = 788.00.
        Assert.Equal(788.00m, Withhold(4, 20000m, "marriedJoint", 1, "E"));
    }

    [Fact]
    public void QualifyingWidowWithNoLetter_WeeklyRateB()
    {
        // Weekly B 962-1,346: 17.31 + 2.7% x 38 = 18.336.
        Assert.Equal(18.34m, Withhold(52, 1000m, "qualifyingWidow"));
    }

    [Fact]
    public void MarriedSeparate_WeeklyRateA()
    {
        // 300 x 1.5% = 4.50.
        Assert.Equal(4.50m, Withhold(52, 300m, "marriedSeparate"));
    }

    [Fact]
    public void BonusPaidAloneIgnoresTheAllowances()
    {
        // Guide p.11: no allowances on a separate bonus. 1,000 x 26 = 26,000; A 20,000-35,000: 300 + 2% x 6,000 = 420; / 26 = 16.154.
        Assert.Equal(16.15m, Withhold(26, 0m, "single", 3, bonus: 1000m));
    }

    [Fact]
    public void BonusPaidWithRegularWagesIsWithheldOnTheCombinedPay()
    {
        // Guide p.11: total the two. 1,500 + 500 = 2,000, the same as the 56.39 biweekly case with 1 allowance.
        Assert.Equal(56.39m, Withhold(26, 1500m, "single", 1, bonus: 500m));
    }

    #endregion

    #region The state file

    [Fact]
    public void WeeklyRateB_1500_RoundsTheTableFigureUpToTheCent()
    {
        // NJ-W4 rate B weekly: 1,500 is over 1,346, so 27.69 + 3.9% x 154 = 27.69 + 6.006 = 33.696, which is 33.70.
        Assert.Equal(33.70m, Withhold(52, 1500m, "single", 0, "B"));
    }

    [Fact]
    public void A401kDeferralLowersStateWagesButNotUnemploymentTdiOrFliWages()
    {
        // The NJDOL Employer Accounts Guide counts employee payments to deferred compensation plans as wages, so with 4,000 less a 200 deferral:
        // state wages 3,800, but unemployment 4,000 x 0.425% = 17.00, TDI 4,000 x 0.19% = 7.60 and FLI 4,000 x 0.23% = 9.20 (2026 rates).
        var employee = UsEngineTestData.Employee("NJ");
        employee.Us!.StateForm.Fields[UsStateForm.FilingStatusKey] = "single";
        employee.Us.Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 200m }];
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate earlier = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine(new FakeStates(new NjWithholding()))
            .Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load("2026-07"), 4000m, yearToDate: earlier));

        UsTaxLine Line(string code) => Assert.Single(result.Taxes, t => t.Code == code);
        Assert.Equal(3800m, Line("state:NJ").TaxableWages);
        Assert.Equal(17.00m, Line("sui:NJ").Employee);
        Assert.Equal(7.60m, Line("program:NJ:TDI").Employee);
        Assert.Equal(9.20m, Line("program:NJ:FLI").Employee);
    }

    [Fact]
    public void StateFileCarriesTheFiguresFromTheGuides()
    {
        Assert.True(Rates.HasIncomeTax);
        Assert.False(Rates.CarriedForward);
        Assert.Equal(["PA"], Rates.Reciprocity);
        Assert.True(Rates.ResidentCredit);
        Assert.Equal(20, Rates.NewHire.Days);
        Assert.Equal(44800m, Rates.Unemployment.WageBase);
        Assert.Equal(0.028m, Rates.Unemployment.NewEmployerRate);
        Assert.Equal(0.00425m, Rates.Unemployment.EmployeeRate);
        Assert.False(Rates.DeductionTaxability["Hsa"].State);
        Assert.False(Rates.DeductionTaxability["SimpleIra"].State);
        Assert.Contains(Rates.Programs, p => p.Code == "FLI" && p.EmployeeRate == 0.0023m && p.WageBase == 171100m);
        Assert.Contains(Rates.Programs, p => p.Code == "TDI" && p.EmployeeRate == 0.0019m && p.WageBase == 171100m);
        Assert.Contains(Rates.Programs, p => p.Code == "TDIER" && p.EmployerRate == 0.005m && p.WageBase == 44800m && p.EmployerRateByCompany);
    }

    [Fact]
    public void Edition2027UsesTheNewWageBasesAndWorkerRatesAndRepeatsTheWithholdingTables()
    {
        UsStateRates nj = UsTestEditions.Load("2027-01").StateFor("NJ", new DateTime(2027, 1, 15))!;

        Assert.False(nj.CarriedForward);
        Assert.Equal(46400m, nj.Unemployment.WageBase);
        Assert.Equal(0.028m, nj.Unemployment.NewEmployerRate);
        Assert.Equal(0.00425m, nj.Unemployment.EmployeeRate);
        Assert.Contains(nj.Programs, p => p.Code == "TDIER" && p.EmployerRate == 0.005m && p.WageBase == 46400m);
        Assert.Contains(nj.Programs, p => p.Code == "TDI" && p.EmployeeRate == 0.0024m && p.WageBase == 177100m);
        Assert.Contains(nj.Programs, p => p.Code == "FLI" && p.EmployeeRate == 0.0024m && p.WageBase == 177100m);
    }

    #endregion

    #region Through the engine

    [Fact]
    public void EnginePay_ShowsStateTaxUnemploymentCrossingTheBaseAndEveryProgram()
    {
        // 2,000 biweekly, single, 1 allowance: state 56.39 (case above). Earlier this year 44,000 under the 44,800 base leaves 800:
        // unemployment 800 x 0.425% = 3.40 worker and 800 x 2.8% = 22.40 employer; TDI 2,000 x 0.19% = 3.80 worker,
        // employer TDI 800 x 0.5% = 4.00; FLI 2,000 x 0.23% = 4.60.
        var employee = UsEngineTestData.Employee("NJ");
        employee.Us!.StateForm.Fields[UsStateForm.FilingStatusKey] = "single";
        employee.Us.StateForm.Fields[UsStateForm.AllowancesKey] = "1";
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = "sui:NJ", TaxableWages = 44000m },
                new UsTaxAmount { Code = "program:NJ:TDIER", TaxableWages = 44000m },
            ],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate earlier = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");

        UsPayResult result = new UsPayrollEngine(new FakeStates(new NjWithholding()))
            .Calculate(UsEngineTestData.Input(employee, rates, 2000m, yearToDate: earlier));

        UsTaxLine Line(string code) => Assert.Single(result.Taxes, t => t.Code == code);
        Assert.Equal(56.39m, Line("state:NJ").Employee);
        Assert.Equal(2000m, Line("state:NJ").TaxableWages);
        Assert.Equal(800m, Line("sui:NJ").TaxableWages);
        Assert.Equal(3.40m, Line("sui:NJ").Employee);
        Assert.Equal(22.40m, Line("sui:NJ").Employer);
        Assert.Equal(3.80m, Line("program:NJ:TDI").Employee);
        Assert.Equal(0m, Line("program:NJ:TDI").Employer);
        Assert.Equal(4.00m, Line("program:NJ:TDIER").Employer);
        Assert.Equal(0m, Line("program:NJ:TDIER").Employee);
        Assert.Equal(4.60m, Line("program:NJ:FLI").Employee);
        Assert.Equal(0m, Line("program:NJ:FLI").Employer);
        Assert.Contains(result.Taxes, t => t.Code == "federal");
        Assert.Contains(result.Taxes, t => t.Code == "social-security");
        Assert.Contains(result.Taxes, t => t.Code == "medicare");
        Assert.Contains(result.Taxes, t => t.Code == "futa");
    }

    #endregion
}
