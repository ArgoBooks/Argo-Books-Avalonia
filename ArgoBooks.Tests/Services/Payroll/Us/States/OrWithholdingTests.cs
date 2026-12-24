using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values are worked by hand from Oregon's Withholding Tax Formulas 150-206-436 (Rev. 12-31-25); the annual figure is divided by the periods and rounded to a whole dollar.
public class OrWithholdingTests
{
    private static readonly DateTime Date = new(2026, 7, 15);
    private static readonly OrWithholding Or = new();

    private static UsStateRates Rates() => UsTestEditions.Load("2026-07").StateFor("OR", Date)!;

    private static UsStateForm Form(string status = "single", int allowances = 0) => new()
    {
        Fields = new Dictionary<string, string> { ["filingStatus"] = status, ["allowances"] = allowances.ToString() },
    };

    private static decimal Annual(decimal wages, decimal federal, string status, int allowances, decimal supplemental = 0m) =>
        Or.Withhold(new UsStateWithholdingInput(Rates(), wages, supplemental, 1, Date, Form(status, allowances), new UsW4(),
            federal, federal, 0m, 0m, true, "OR"));

    private static decimal Periodic(decimal annualWages, decimal annualFederal, int periods, string status, int allowances) =>
        Or.Withhold(new UsStateWithholdingInput(Rates(), annualWages / periods, 0m, periods, Date, Form(status, allowances), new UsW4(),
            annualFederal / periods, annualFederal / periods, 0m, 0m, true, "OR"));

    [Fact]
    public void IsImplementedAndDrawsTheOrW4()
    {
        Assert.True(Or.IsImplemented);
        Assert.Equal(["filingStatus", "allowances", "noCertificate"], Or.FormFields.Select(f => f.Key).ToArray());
        Assert.Equal(["single", "married", "marriedHigherSingle"], Or.FormFields[0].Options!.Select(o => o.Key).ToArray());
    }

    [Fact]
    public void Guide_Example1_Annual()
    {
        // BASE 21,090; 941 + (21,090 - 11,400) x 0.0875 = 1,788.875, the guide's 1,789.
        Assert.Equal(1789m, Annual(25000m, 1000m, "single", 0));
    }

    [Theory]
    [InlineData(12, 149)]
    [InlineData(24, 75)]
    [InlineData(26, 69)]
    [InlineData(52, 34)]
    [InlineData(260, 7)]
    public void OtherPayPeriods_OfTheExample1Wages(int periods, int expected)
    {
        // 1,788.875 divided by 12, 24, 26, 52 and 260 gives 149.07, 74.54, 68.80, 34.40 and 6.88.
        Assert.Equal(expected, Periodic(25000m, 1000m, periods, "single", 0));
    }

    [Fact]
    public void BonusPay_WithRegularWages_RunsThroughTheFormula_LessTheFederalTaxOnBoth()
    {
        // The federal tax is 1,000 on the 25,000 regular wages plus 22% x 5,000 = 1,100 on the bonus, 2,100 in all.
        // 150-206-436 Q&A 5: the bonus is wages, so BASE = 30,000 - 2,100 - 2,910 = 24,990; 941 + 13,590 x 0.0875 = 2,130.125.
        decimal tax = Or.Withhold(new UsStateWithholdingInput(Rates(), 25000m, 5000m, 1, Date, Form("single", 0), new UsW4(),
            2100m, 1000m, 0m, 0m, true, "OR"));

        Assert.Equal(2130m, tax);
    }

    [Fact]
    public void BonusPay_WithRegularWages_HighEarner_PhaseOutRemovesTheFederalSubtraction()
    {
        // Single, 1 allowance, 3,000 salary + 3,000 bonus biweekly: 6,000 x 26 = 156,000 is past 145,000 (cap 0) and past 100,000 (no allowances).
        // BASE 156,000 - 2,910 = 153,090; 10,618 + 28,090 x 0.099 = 13,398.91; / 26 = 515.34, so 515.
        decimal tax = Or.Withhold(new UsStateWithholdingInput(Rates(), 3000m, 3000m, 26, Date, Form("single", 1), new UsW4(),
            960m, 300m, 0m, 0m, true, "OR"));

        Assert.Equal(515m, tax);
    }

    [Fact]
    public void Guide_Example3_SingleThreeAllowancesPhaseOut()
    {
        // 132,000 sits in the 130,000 step (5,250 cap); married formula, 5,820 deduction; single over 100,000 loses allowances.
        // BASE 132,000 - 5,250 - 5,820 = 120,930; 1,357 + (120,930 - 22,800) x 0.0875 = 9,943.375.
        Assert.Equal(9943m, Annual(132000m, 21098m, "single", 4));
    }

    [Fact]
    public void Guide_Example4_MarriedAtHigherSingleRate_NoFederalSubtractionNoAllowances()
    {
        // 175,000 is past 145,000 so the cap is 0; 4 allowances use the 5,820 table but single over 100,000 zeroes them.
        // BASE 175,000 - 0 - 5,820 = 169,180; 1,357 + (169,180 - 22,800) x 0.0875 = 14,165.25.
        Assert.Equal(14165m, Annual(175000m, 30000m, "marriedHigherSingle", 4));
    }

    [Fact]
    public void SingleUnder50k_MiddleBracket_FormulaPage6()
    {
        // BASE 45,000 - 3,000 - 2,910 = 39,090; 941 + 27,690 x 0.0875 = 3,363.875 (married at single rate, 0 allowances).
        Assert.Equal(3364m, Annual(45000m, 3000m, "marriedHigherSingle", 0));
    }

    [Fact]
    public void MarriedUnder50k_TopBracketWithTwoAllowances_FormulaPage6()
    {
        // BASE 40,000 - 2,000 - 5,820 = 32,180; 1,620 + 9,380 x 0.0875 = 2,440.75; less 263 x 2 = 1,914.75.
        Assert.Equal(1915m, Annual(40000m, 2000m, "married", 2));
    }

    [Fact]
    public void MarriedUnder50k_Monthly_DividesByTwelve()
    {
        // 1,914.75 / 12 = 159.56.
        Assert.Equal(160m, Periodic(40000m, 2000m, 12, "married", 2));
    }

    [Fact]
    public void SingleThreeAllowances_UsesMarriedTableAndDeduction_Biweekly()
    {
        // BASE 30,000 - 1,500 - 5,820 = 22,680; 695 + 13,580 x 0.0675 = 1,611.65; less 263 x 3 = 822.65; / 26 = 31.64.
        Assert.Equal(32m, Periodic(30000m, 1500m, 26, "single", 3));
    }

    [Fact]
    public void SingleLowWages_FirstBracketNoAllowances_Monthly()
    {
        // BASE 4,200 - 0 - 2,910 = 1,290; 263 + 1,290 x 0.0475 = 324.275; / 12 = 27.02.
        Assert.Equal(27m, Periodic(4200m, 0m, 12, "single", 0));
    }

    [Fact]
    public void WageTooLowToWithhold_BaseBelowZeroWithAllowanceCreditIsZero()
    {
        // BASE 2,000 - 2,910 is below zero so 0; 0 - 263 x 1 is negative, so zero.
        Assert.Equal(0m, Annual(2000m, 0m, "single", 1));
    }

    [Fact]
    public void NegativeResultIsZero_FaqTen()
    {
        // 324.275 - 263 x 2 is negative, so zero.
        Assert.Equal(0m, Annual(4200m, 0m, "single", 2));
    }

    [Fact]
    public void NoWagesNoTax()
    {
        Assert.Equal(0m, Annual(0m, 0m, "single", 0));
    }

    [Fact]
    public void SingleOver50k_UsesHigherFormula()
    {
        // BASE 60,000 - 6,000 - 2,910 = 51,090; 678 + 39,690 x 0.0875 = 4,150.875.
        Assert.Equal(4151m, Annual(60000m, 6000m, "single", 0));
    }

    [Fact]
    public void SingleOver50k_FederalSubtractionIsCappedAt8750()
    {
        // 80,000 with 9,000 federal: cap 8,750; BASE 68,340; 678 + 56,940 x 0.0875 = 5,660.25; less 263 x 2 = 5,134.25.
        Assert.Equal(5134m, Annual(80000m, 9000m, "single", 2));
    }

    [Fact]
    public void SingleOver100k_AllowancesAreZero()
    {
        // 110,000, cap 8,750; BASE 98,340; 678 + 86,940 x 0.0875 = 8,285.25, with 2 allowances ignored.
        Assert.Equal(8285m, Annual(110000m, 12000m, "single", 2));
    }

    [Fact]
    public void MarriedOver50k_KeepsAllowancesUnder200k()
    {
        // 150,000, married cap 8,750; BASE 135,430; 1,357 + 112,630 x 0.0875 = 11,212.125; less 526 = 10,686.125.
        Assert.Equal(10686m, Annual(150000m, 20000m, "married", 2));
    }

    [Fact]
    public void SingleTopBracket_NinePointNinePercent()
    {
        // 400,000 single: cap 0; BASE 397,090; 10,618 + (397,090 - 125,000) x 0.099 = 37,554.91.
        Assert.Equal(37555m, Annual(400000m, 100000m, "single", 0));
    }

    [Fact]
    public void MarriedTopBracket_AllowancesZeroOver200k()
    {
        // 400,000 married: cap 0 (past 290,000); BASE 394,180; 21,237 + 144,180 x 0.099 = 35,510.82.
        Assert.Equal(35511m, Annual(400000m, 80000m, "married", 2));
    }

    [Fact]
    public void SupplementalWages_OnTheRegularPayday_AreWagesForTheFormula()
    {
        // 350 + 5,000 a month is 64,200 a year, in the higher table with the 8,750 cap and no federal tax to subtract.
        // BASE 64,200 - 2,910 = 61,290; 678 + 49,890 x 0.0875 = 5,043.375; / 12 = 420.28, so 420.
        decimal tax = Or.Withhold(new UsStateWithholdingInput(Rates(), 350m, 5000m, 12, Date, Form("single", 0), new UsW4(),
            0m, 0m, 0m, 0m, true, "OR"));
        Assert.Equal(420m, tax);
    }

    [Fact]
    public void NoOrW4OnFile_WithholdsEightPercentOfWages()
    {
        // 150-206-436, HB 2119: 8% of wages until the employee files an OR-W-4; 2,000 x 8% = 160.00, where the formula with 150 of federal tax gives about 140.
        var form = Form();
        form.Fields["noCertificate"] = "true";
        decimal tax = Or.Withhold(new UsStateWithholdingInput(Rates(), 2000m, 0m, 26, Date, form, new UsW4(),
            150m, 150m, 0m, 0m, true, "OR"));
        Assert.Equal(160.00m, tax);
    }

    [Fact]
    public void SupplementalWages_PaidOnTheirOwn_AreTakenAtEightPercent()
    {
        // 150-206-436: supplemental wages paid at a different time than the regular payday may be withheld at 8%; 5,000 x 8% = 400.00.
        decimal tax = Or.Withhold(new UsStateWithholdingInput(Rates(), 0m, 5000m, 12, Date, Form("single", 0), new UsW4(),
            1100m, 0m, 0m, 0m, true, "OR", EarlierRegularWages: 350m));
        Assert.Equal(400.00m, tax);
    }

    [Fact]
    public void Rates2027_UnemploymentAndPaidLeaveFromTheOedPage_WithholdingFromThe2027Formulas()
    {
        // Oregon Employment Department 2027 page: wage base 58,600, new employer 2.1%, Paid Leave to 192,300; withholding from formulas 150-206-436 (Rev. 12-09-26).
        UsStateRates r = UsTestEditions.Load("2027-01").StateFor("OR", new DateTime(2027, 1, 15))!;
        Assert.Equal(58600m, r.Unemployment.WageBase);
        Assert.Equal(0.021m, r.Unemployment.NewEmployerRate);
        Assert.Equal(192300m, Assert.Single(r.Programs, p => p.Code == "paid-leave").WageBase);
        Assert.False(r.CarriedForward);
        Assert.Equal(272m, r.Withholding.GetProperty("creditPerAllowance").GetDecimal());

        // Annual 25,000 with 1,000 federal, single: BASE 25,000 - 1,000 - 3,000 = 21,000; 971 + (21,000 - 11,750) x 0.0875 = 1,780.375 -> 1,780.
        DateTime payDate = new(2027, 1, 15);
        Assert.Equal(1780m, Or.Withhold(new UsStateWithholdingInput(r, 25000m, 0m, 1, payDate, Form(), new UsW4(), 1000m, 1000m, 0m, 0m, true, "OR")));
    }

    [Fact]
    public void ThroughTheEngine_WithholdingUnemploymentAcrossTheBaseAndPaidLeave()
    {
        // 2,000 biweekly is 52,000 a year, federal exempt: BASE 49,090; 678 + 37,690 x 0.0875 = 3,975.875; / 26 = 152.92, so 153.
        // Unemployment: 56,700 - 55,000 earlier = 1,700 taxable x 2.4% = 40.80. Paid Leave: 2,000 x 0.6% = 12.00 and x 0.4% = 8.00.
        var employee = Employee("OR");
        employee.Us = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = Form() };
        UsYearToDate ytd;
        ytd = UsYearToDateFor(employee, ("sui:OR", 55000m, 0m));
        var engine = new UsPayrollEngine(new FakeStates(Or));

        UsPayResult result = engine.Calculate(Input(employee, UsTestEditions.Load("2026-07"), 2000m, yearToDate: ytd, employeeCount: 30));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:OR");
        Assert.Equal(153m, state.Employee);
        Assert.Equal("Oregon Department of Revenue", state.AgencyName);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:OR");
        Assert.Equal(1700m, sui.TaxableWages);
        Assert.Equal(40.80m, sui.Employer);
        UsTaxLine leave = Assert.Single(result.Taxes, t => t.Code == "program:OR:paid-leave");
        Assert.Equal(12.00m, leave.Employee);
        Assert.Equal(8.00m, leave.Employer);
        Assert.Equal(0m, Assert.Single(result.Taxes, t => t.Code == "federal").Employee);
    }

    private static UsYearToDate UsYearToDateFor(Employee employee, params (string Code, decimal Wages, decimal Withheld)[] taxes)
    {
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = taxes.Select(t => new UsTaxAmount { Code = t.Code, TaxableWages = t.Wages, Withheld = t.Withheld }).ToList(),
        };
        var data = new ArgoBooks.Core.Data.CompanyData();
        data.Employees.Add(employee);
        return UsYearToDate.For(data, employee, PayDate, null);
    }
}
