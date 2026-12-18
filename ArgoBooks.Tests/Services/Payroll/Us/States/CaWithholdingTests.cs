using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Expected values come from the DE 44 Rev. 52 (4-26) Method B examples and tables, and from the 2027 Method B schedules, worked by hand.
public class CaWithholdingTests
{
    private static readonly DateTime Pay2026 = new(2026, 7, 15);
    private static readonly DateTime Pay2027 = new(2027, 2, 15);

    private static UsStateForm Form(string status = "single", int allowances = 0, int estimated = 0, bool military = false)
    {
        var form = new UsStateForm();
        form.Fields[UsStateForm.FilingStatusKey] = status;
        form.Fields[UsStateForm.AllowancesKey] = allowances.ToString();
        form.Fields["estimatedDeductionAllowances"] = estimated.ToString();
        form.Fields["militarySpouse"] = military ? "true" : "false";
        return form;
    }

    private static decimal Withhold(decimal wages, int periods, UsStateForm form, DateTime? payDate = null, decimal supplemental = 0m)
    {
        DateTime date = payDate ?? Pay2026;
        UsStateRates rates = UsTestEditions.Load(date.Year == 2027 ? "2027-01" : "2026-07").StateFor("CA", date)!;
        return new CaWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, date, form, new UsW4(), 0m, 0m, 0m, 0m, true, "CA"));
    }

    [Fact]
    public void ThisClassIsImplementedForCalifornia()
    {
        var ca = new CaWithholding();

        Assert.True(ca.IsImplemented);
        Assert.Equal("CA", ca.State);
    }

    #region 2026 worked examples (DE 44 pages 43 to 45)

    [Fact]
    public void Guide2026_ExampleA_WeeklyBelowTheLowIncomeAmount_NothingWithheld() =>
        Assert.Equal(0m, Withhold(210m, 52, Form("single", 1)));

    [Fact]
    public void Guide2026_ExampleB_BiweeklyMarriedThreeAllowancesOneForEstimatedDeductions() =>
        // 1600 - 38 = 1562; - 439 = 1123; 5.96 + 9.37 = 15.33; credit for 2 regular 12.95; 2.38.
        Assert.Equal(2.38m, Withhold(1600m, 26, Form("married", 2, 1)));

    [Fact]
    public void Guide2026_ExampleC_MonthlyMarriedFiveAllowances() =>
        // 5100 - 951 = 4149; 50.62 + 20.33 = 70.95; credit 70.13; 0.82.
        Assert.Equal(0.82m, Withhold(5100m, 12, Form("married", 5)));

    [Fact]
    public void Guide2026_ExampleD_WeeklyHeadOfHouseholdThreeAllowances() =>
        // 950 - 219 = 731; 6.71 + 4.69 = 11.40; credit 9.71; 1.69.
        Assert.Equal(1.69m, Withhold(950m, 52, Form("headOfHousehold", 3)));

    [Fact]
    public void Guide2026_ExampleE_AnnualTaxOnFiftySevenThousandSixHundredMarriedFourAllowances() =>
        // Annual table: 57600 - 11412 = 46188; 528.66 + 243.74 = 772.40; credit 673.20; 99.20.
        Assert.Equal(99.20m, Withhold(57600m, 1, Form("married", 4)));

    [Fact]
    public void Guide2026_ExampleF_AnnualTaxOnFiftySevenThousandMarriedFourAllowances() =>
        // 57000 - 11412 = 45588; 515.46 + 243.74 = 759.20; credit 673.20; 86.00.
        Assert.Equal(86.00m, Withhold(57000m, 1, Form("married", 4)));

    #endregion

    #region 2027 worked examples (2027 Method B schedules pages 2 to 4)

    [Fact]
    public void Guide2027_ExampleA_WeeklyBelowTheLowIncomeAmount_NothingWithheld() =>
        Assert.Equal(0m, Withhold(210m, 52, Form("single", 1), Pay2027));

    [Fact]
    public void Guide2027_ExampleB_BiweeklyMarriedThreeAllowancesOneForEstimatedDeductions() =>
        // 1600 - 38 = 1562; - 454 = 1108; 5.02 + 9.68 = 14.70; credit 13.37; 1.33.
        Assert.Equal(1.33m, Withhold(1600m, 26, Form("married", 2, 1), Pay2027));

    [Fact]
    public void Guide2027_ExampleC_MonthlyMarriedFiveAllowances() =>
        // 5500 - 983 = 4517; 57.40 + 20.99 = 78.39; credit 72.42; 5.97.
        Assert.Equal(5.97m, Withhold(5500m, 12, Form("married", 5), Pay2027));

    [Fact]
    public void Guide2027_ExampleD_WeeklyHeadOfHouseholdThreeAllowances() =>
        // 950 - 227 = 723; 6.20 + 4.85 = 11.05; credit 10.03; 1.02.
        Assert.Equal(1.02m, Withhold(950m, 52, Form("headOfHousehold", 3), Pay2027));

    [Fact]
    public void Guide2027_ExampleE_AnnualTaxOnFiftySevenThousandSixHundredMarriedFourAllowances() =>
        // 57600 - 11800 = 45800; 503.54 + 252.03 = 755.57; credit 695.20; 60.37.
        Assert.Equal(60.37m, Withhold(57600m, 1, Form("married", 4), Pay2027));

    [Fact]
    public void Guide2027_ExampleF_AnnualTaxOnFiftySevenThousandMarriedFourAllowances() =>
        // 57000 - 11800 = 45200; 490.34 + 252.03 = 742.37; credit 695.20; 47.17.
        Assert.Equal(47.17m, Withhold(57000m, 1, Form("married", 4), Pay2027));

    #endregion

    #region 2027 tables worked for the calculator cases

    [Fact]
    public void Weekly2027_SingleNoAllowances_FifteenHundred() =>
        // 1500 - 113 = 1387; 43.47 + 8.8% x (1387 - 1144) = 43.47 + 21.384 = 64.854; no allowance credit; 64.85.
        Assert.Equal(64.85m, Withhold(1500m, 52, Form("single"), Pay2027));

    [Fact]
    public void Biweekly2027_MarriedNoAllowances_ThreeThousand() =>
        // Married 0 or 1 column: 3000 - 227 = 2773; 36.26 + 4.4% x (2773 - 2088) = 36.26 + 30.14 = 66.40.
        Assert.Equal(66.40m, Withhold(3000m, 26, Form("married"), Pay2027));

    [Fact]
    public void SemiMonthly2027_SingleNoAllowances_ThirtyEightHundred() =>
        // 3800 - 246 = 3554; 151.73 + 10.23% x (3554 - 3133) = 151.73 + 43.0683 = 194.7983; 194.80.
        Assert.Equal(194.80m, Withhold(3800m, 24, Form("single"), Pay2027));

    [Fact]
    public void Biweekly2027_SingleNoAllowances_FiveThousand() =>
        // 5000 - 227 = 4773; 140.10 + 10.23% x (4773 - 2892) = 140.10 + 192.4263 = 332.5263; 332.53.
        Assert.Equal(332.53m, Withhold(5000m, 26, Form("single"), Pay2027));

    #endregion

    #region Hand-worked cases from the 2026 tables

    [Fact]
    public void SemiMonthlySingle_Table17_ThreeThousandNoAllowances() =>
        // Low income 787; standard deduction 238; 3000 - 238 = 2762; table 17 over 2398: 91.12 + 8.8% x 364 = 123.152; 123.15.
        Assert.Equal(123.15m, Withhold(3000m, 24, Form("single", 0)));

    [Fact]
    public void WeeklySingle_Table23_OneAllowance() =>
        // Standard deduction 110; 700 - 110 = 590; table 23 over 505: 8.76 + 4.4% x 85 = 12.50; credit 3.24; 9.26.
        Assert.Equal(9.26m, Withhold(700m, 52, Form("single", 1)));

    [Fact]
    public void MonthlyHeadOfHousehold_Table22_TwoAllowances() =>
        // Standard deduction 951; 10000 - 951 = 9049; table 22 over 8250: 331.54 + 10.23% x 799 = 413.2777; credit 28.05; 385.2277; 385.23.
        Assert.Equal(385.23m, Withhold(10000m, 12, Form("headOfHousehold", 2)));

    [Fact]
    public void AnnualSingleTopBracket_Table5_OverOneMillion() =>
        // 1200000 - 5706 = 1194294; table 5 over 1000000: 114220.27 + 14.63% x 194294 = 142645.4822; 142645.48.
        Assert.Equal(142645.48m, Withhold(1200000m, 1, Form("single", 0)));

    [Fact]
    public void BiweeklySingle_TwelveEstimatedDeductionAllowances_Table2MultipliesTheOneAllowanceAmount() =>
        // Table 2 note: 38 x 12 = 456; 3000 - 456 = 2544; - 219 = 2325; table 26 over 2214: 84.16 + 8.8% x 111 = 93.928; 93.93.
        Assert.Equal(93.93m, Withhold(3000m, 26, Form("single", 0, 12)));

    [Fact]
    public void WeeklyMarried_ElevenRegularAllowances_Table4MultipliesTheOneAllowanceAmount() =>
        // 3000 - 219 = 2781; table 24 over 2214: 84.16 + 8.8% x 567 = 134.056; credit 3.24 x 11 = 35.64; 98.416; 98.42.
        Assert.Equal(98.42m, Withhold(3000m, 52, Form("married", 11)));

    [Fact]
    public void BiweeklyMarriedOneAllowance_UsesTheZeroOrOneColumns() =>
        // Standard deduction 219 (not 439); 1000 - 219 = 781; table 27 first row: 1.1% x 781 = 8.591; credit 6.47; 2.121; 2.12.
        Assert.Equal(2.12m, Withhold(1000m, 26, Form("married", 1)));

    [Fact]
    public void WeeklyMarriedTwoAllowances_Table24_UsesTheTwoOrMoreColumns() =>
        // Standard deduction 219 (2 or more); 1000 - 219 = 781; table 24 over 426: 4.69 + 2.2% x 355 = 12.50; credit 6.47; 6.03.
        Assert.Equal(6.03m, Withhold(1000m, 52, Form("married", 2)));

    [Fact]
    public void WeeklyMarriedTwelveAllowances_CreditLargerThanTax_NothingWithheld() =>
        // 1500 - 219 = 1281; table 24 over 1010: 17.54 + 4.4% x 271 = 29.464; credit 3.24 x 12 = 38.88; negative, so 0.
        Assert.Equal(0m, Withhold(1500m, 52, Form("married", 12)));

    [Fact]
    public void WeeklySingle_WagesEqualToTheLowIncomeAmount_NothingWithheld() =>
        // Table 1: wages less than or equal to 363 are not withheld on.
        Assert.Equal(0m, Withhold(363m, 52, Form("single", 0)));

    [Fact]
    public void BiweeklySingle_SupplementalPaidWithRegularPay_IsTaxedAsRegularWages() =>
        // DE 44 page 18: 2000 + 1000 = 3000; 3000 - 219 = 2781; table 26 over 2214: 84.16 + 8.8% x 567 = 134.056; 134.06.
        Assert.Equal(134.06m, Withhold(2000m, 26, Form("single", 0), supplemental: 1000m));

    [Fact]
    public void MilitarySpouseBox_NothingWithheld() =>
        Assert.Equal(0m, Withhold(3000m, 26, Form("single", 0, military: true)));

    [Fact]
    public void NoCertificate_UsesSingleWithZeroAllowances() =>
        // DE 4: without a certificate the employer uses Single with zero allowances, as in the 3000 case above.
        Assert.Equal(134.06m, Withhold(3000m, 26, new UsStateForm()));

    [Fact]
    public void NonStandardPeriodCount_AnnualisesThenDividesByThePeriods()
    {
        // 36 periods of 1600 annualise to 57600; married 4 allowances gives 99.20 a year (example E); 99.20 / 36 = 2.7555; 2.76.
        Assert.Equal(2.76m, Withhold(1600m, 36, Form("married", 4)));
    }

    #endregion

    #region Form and rates

    [Fact]
    public void TheFormMatchesTheDe4()
    {
        IReadOnlyList<UsStateFormField> fields = new CaWithholding().FormFields;

        Assert.Equal(["filingStatus", "allowances", "estimatedDeductionAllowances", "militarySpouse"], fields.Select(f => f.Key));
        Assert.Equal(["single", "married", "headOfHousehold"], fields[0].Options!.Select(o => o.Key));
    }

    [Fact]
    public void Edition2027IsFilledFromTheGuideNotCarriedForward()
    {
        UsStateRates rates = UsTestEditions.Load("2027-01").StateFor("CA", Pay2027)!;

        Assert.True(rates.HasIncomeTax);
        Assert.False(rates.CarriedForward);
        Assert.Equal(0.014m, Assert.Single(rates.Programs, p => p.Code == "SDI").EmployeeRate);
    }

    #endregion

    #region Through the engine

    [Fact]
    public void Engine_ChargesStateTaxUnemploymentAndProgramsCrossingTheirWageBases()
    {
        // Biweekly 3000 single: tax 134.06 (hand case above). UI base 7000 with 6000 earlier: 1000 x 3.4% = 34.00.
        // ETT likewise 1000 x 0.1% = 1.00. SDI has no base: 3000 x 1.3% = 39.00 from the employee.
        Employee employee = Employee("CA");
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = "sui:CA", TaxableWages = 6000m, Withheld = 0m },
                new UsTaxAmount { Code = "program:CA:ETT", TaxableWages = 6000m, Withheld = 0m },
            ],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsPayrollRateTable rates = UsTestEditions.Load("2026-07");

        UsPayResult result = new UsPayrollEngine().Calculate(
            Input(employee, rates, 3000m, yearToDate: UsYearToDate.For(data, employee, PayDate, null)));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:CA");
        Assert.Equal(134.06m, state.Employee);
        Assert.Equal("state:CA", state.AgencyId);

        UsTaxLine ui = Assert.Single(result.Taxes, t => t.Code == "sui:CA");
        Assert.Equal(1000m, ui.TaxableWages);
        Assert.Equal(34.00m, ui.Employer);

        UsTaxLine sdi = Assert.Single(result.Taxes, t => t.Code == "program:CA:SDI");
        Assert.Equal(39.00m, sdi.Employee);
        Assert.Equal(0m, sdi.Employer);

        UsTaxLine ett = Assert.Single(result.Taxes, t => t.Code == "program:CA:ETT");
        Assert.Equal(1000m, ett.TaxableWages);
        Assert.Equal(1.00m, ett.Employer);
        Assert.Equal(0m, ett.Employee);
    }

    #endregion
}
