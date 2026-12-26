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

// Circular M 2026 percentage method: wages - the Social Security and Medicare withheld (until 2,000 for the year is reached) - exemption factors, annualized, 5% up to 1,107,750 and 9% above, then the head of household and blindness reductions.
// Every expected value is hand arithmetic from that method or a published table value or worked example, never a run of the code.
public class MaWithholdingTests
{
    private static readonly MaWithholding Ma = new();

    private static UsStateRates Rates(string edition = "2026-07") =>
        UsTestEditions.Load(edition).StateFor("MA", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(int exemptions, bool hoh = false, bool blind = false, bool spouseBlind = false, bool student = false, bool msrra = false)
    {
        var form = new UsStateForm();
        form.Fields["exemptions"] = exemptions.ToString();
        form.Fields["headOfHousehold"] = hoh.ToString();
        form.Fields["blind"] = blind.ToString();
        form.Fields["spouseBlind"] = spouseBlind.ToString();
        form.Fields["student"] = student.ToString();
        form.Fields["msrra"] = msrra.ToString();
        return form;
    }

    // Unless a test says otherwise, the Social Security (6.2%) and Medicare (1.45%) on the wages are withheld as the engine passes them, each rounded to the cent.
    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal bonus = 0m, decimal priorBonus = 0m, bool resident = true, string home = "MA",
        decimal? fica = null, decimal ficaBefore = 0m) =>
        Ma.Withhold(new UsStateWithholdingInput(Rates(), wages, bonus, periods, new DateTime(2026, 7, 15),
            form, new UsW4(), 0m, 0m, 0m, priorBonus, resident, home,
            fica ?? Math.Round(wages * 0.062m, 2, MidpointRounding.AwayFromZero) + Math.Round(wages * 0.0145m, 2, MidpointRounding.AwayFromZero), ficaBefore));

    [Fact]
    public void Implemented() => Assert.True(Ma.IsImplemented);

    [Fact]
    public void FormFields_AreTheM4Lines()
    {
        Assert.Equal(["exemptions", "headOfHousehold", "blind", "spouseBlind", "student", "msrra"], Ma.FormFields.Select(f => f.Key).ToArray());
        Assert.Equal(UsStateFormFieldKind.Count, Ma.FormFields[0].Kind);
        Assert.All(Ma.FormFields.Skip(1), f => Assert.Equal(UsStateFormFieldKind.Toggle, f.Kind));
    }

    [Fact]
    public void FileCarriesTheGuideFigures()
    {
        UsStateRates r = Rates();
        MaFormula f = r.Formula<MaFormula>();
        Assert.Equal(0.05m, f.Rate);
        Assert.Equal(0.09m, f.SurtaxRate);
        Assert.Equal(1107750m, f.SurtaxThreshold);
        Assert.Equal(15000m, r.Unemployment.WageBase);
        Assert.Equal(0.0242m, r.Unemployment.NewEmployerRate);
        Assert.Equal(14, r.NewHire.Days);
        Assert.Empty(r.Reciprocity);
        Assert.False(r.ResidentCredit);
        Assert.False(r.CarriedForward);
    }

    // Circular M weekly wage-bracket table, 0 exemptions column, row midpoints: 155 -> 7.16 (FICA 11.86), 165 -> 7.62 (FICA 12.62).
    // From the 500 row up the table spreads the 2,000 evenly at 38.46 a week, and this class follows the percentage method's yearly limit instead.
    [Theory]
    [InlineData(155, 7.16)]
    [InlineData(165, 7.62)]
    public void WeeklyTable_ZeroExemptionsColumn(decimal wages, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, 52, Form(0)));

    [Fact]
    public void Biweekly_OneExemption_Step1To5()
    {
        // 2,000 - FICA 124.00 + 29.00 = 153.00 - exemption 38 + 131 = 169 = 1,678.00 x 5% = 83.90
        Assert.Equal(83.90m, Tax(2000m, 26, Form(1)));
    }

    [Fact]
    public void Weekly_TwoExemptions()
    {
        // FICA 62.00 + 14.50 = 76.50; exemption 19 x 2 + 66 = 104; 1,000 - 76.50 - 104 = 819.50 x 5% = 40.975
        Assert.Equal(40.98m, Tax(1000m, 52, Form(2)));
    }

    [Fact]
    public void Semimonthly_ThreeExemptions()
    {
        // FICA 186.00 + 43.50 = 229.50; exemption 42 x 3 + 141 = 267; 3,000 - 229.50 - 267 = 2,503.50 x 5% = 125.175
        Assert.Equal(125.18m, Tax(3000m, 24, Form(3)));
    }

    [Fact]
    public void Monthly_FiveExemptions_OnePersonalFourSpouse()
    {
        // FICA 372.00 + 87.00 = 459.00; exemption 83 x 5 + 284 = 699; 6,000 - 459 - 699 = 4,842.00 x 5% = 242.10
        Assert.Equal(242.10m, Tax(6000m, 12, Form(5)));
    }

    [Fact]
    public void Daily_OneExemption()
    {
        // FICA 12.40 + 2.90 = 15.30; exemption 3 x 1 + 9 = 12; 200 - 15.30 - 12 = 172.70 x 5% = 8.635
        Assert.Equal(8.64m, Tax(200m, 260, Form(1)));
    }

    [Fact]
    public void QuarterlyPeriod_UsesTheAnnualFactorsDividedByPeriods()
    {
        // Annual factor 1,000 + 3,400 = 4,400 / 4 = 1,100; FICA 620.00 + 145.00 = 765.00; 10,000 - 765 - 1,100 = 8,135.00 x 5% = 406.75
        Assert.Equal(406.75m, Tax(10000m, 4, Form(1)));
    }

    [Theory]
    // Weekly 1 exemption, 150 is under 154 so nothing is withheld
    [InlineData(150, 52, 0)]
    // Biweekly 2 exemptions, 300 is under 308
    [InlineData(300, 26, 0)]
    // Monthly 1 exemption, 600 is under 667
    [InlineData(600, 12, 0)]
    // Semimonthly 1 exemption, 330 is under 333
    [InlineData(330, 24, 0)]
    public void WageBelowTheMinimum_WithAnExemption_WithholdsNothing(decimal wages, int periods, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, periods, Form(1)));

    [Fact]
    public void WageAtTheMinimum_IsWithheld()
    {
        // Weekly 1 exemption, 154: FICA 9.55 + 2.23 = 11.78; 154 - 11.78 - 85 = 57.22 x 5% = 2.861
        Assert.Equal(2.86m, Tax(154m, 52, Form(1)));
    }

    [Fact]
    public void WageBelowTheMinimum_WithNoExemptions_IsStillWithheld()
    {
        // Weekly 0 exemptions, 150: FICA 9.30 + 2.18 = 11.48; 138.52 x 5% = 6.926
        Assert.Equal(6.93m, Tax(150m, 52, Form(0)));
    }

    [Fact]
    public void HeadOfHousehold_SubtractsTheWeeklyReduction()
    {
        // FICA 37.20 + 8.70 = 45.90; 600 - 45.90 = 554.10 x 5% = 27.705; less 2.31 = 25.395
        Assert.Equal(25.40m, Tax(600m, 52, Form(0, hoh: true)));
    }

    [Fact]
    public void BlindEmployeeAndBlindSpouse_SubtractTheReductionForEach()
    {
        // 27.705 - 2 x 2.12 = 23.465
        Assert.Equal(23.47m, Tax(600m, 52, Form(0, blind: true, spouseBlind: true)));
    }

    [Fact]
    public void HeadOfHouseholdAndBlind_SubtractBothReductions()
    {
        // 27.705 - 2.31 - 2.12 = 23.275
        Assert.Equal(23.28m, Tax(600m, 52, Form(0, hoh: true, blind: true)));
    }

    [Fact]
    public void ReductionsNeverTakeTheTaxBelowZero()
    {
        // Biweekly 0 exemptions, 160: FICA 12.24; 147.76 x 5% = 7.388; less 4.62 + 2 x 4.23 = 13.08 gives under zero
        Assert.Equal(0m, Tax(160m, 26, Form(0, hoh: true, blind: true, spouseBlind: true)));
    }

    [Fact]
    public void TopBracket_WeeklyWagesOver1107750AYear()
    {
        // FICA 1,860.00 + 435.00 = 2,295.00 is held to the year's 2,000; (30,000 - 2,000) x 52 = 1,456,000; 5% x 1,107,750 = 55,387.50 + 9% x 348,250 = 31,342.50 = 86,730.00; / 52 = 1,667.8846
        Assert.Equal(1667.88m, Tax(30000m, 52, Form(0)));
    }

    [Fact]
    public void FirstPayOfTheYear_DeductsAllOfItsSocialSecurityAndMedicare()
    {
        // Weekly 1,500, 0 exemptions: FICA 93.00 + 21.75 = 114.75, nothing earlier; 1,500 - 114.75 = 1,385.25 x 5% = 69.2625
        Assert.Equal(69.26m, Tax(1500m, 52, Form(0), fica: 114.75m));
    }

    [Fact]
    public void SocialSecurityAndMedicareCrossingTheYearsLimit_DeductsOnlyWhatIsLeft()
    {
        // 17 weeks earlier withheld 17 x 114.75 = 1,950.75, so 49.25 of the 2,000 is left; 1,500 - 49.25 = 1,450.75 x 5% = 72.5375
        Assert.Equal(72.54m, Tax(1500m, 52, Form(0), fica: 114.75m, ficaBefore: 1950.75m));
    }

    [Fact]
    public void SocialSecurityAndMedicarePastTheYearsLimit_DeductsNothing()
    {
        // 18 weeks earlier withheld 18 x 114.75 = 2,065.50, past the 2,000; 1,500 x 5% = 75.00
        Assert.Equal(75.00m, Tax(1500m, 52, Form(0), fica: 114.75m, ficaBefore: 2065.50m));
    }

    [Fact]
    public void A401kDeferral_LowersTheWagesButNotTheSocialSecurityAndMedicareDeducted()
    {
        // Semimonthly 4,000 less a 5% 401(k) leaves 3,800 of wages; FICA is on the full 4,000: 248.00 + 58.00 = 306.00; 3,800 - 306 = 3,494 x 5% = 174.70
        Assert.Equal(174.70m, Tax(3800m, 24, Form(0), fica: 306.00m));
    }

    [Fact]
    public void FullTimeStudentBox_WithholdsNothing() =>
        Assert.Equal(0m, Tax(2000m, 26, Form(1, student: true), bonus: 500m));

    [Fact]
    public void MsrraBox_WithholdsNothing() =>
        Assert.Equal(0m, Tax(2000m, 26, Form(1, msrra: true)));

    [Fact]
    public void Nonresident_IsWithheldTheSameWay() =>
        Assert.Equal(83.90m, Tax(2000m, 26, Form(1), resident: false, home: "NH"));

    [Fact]
    public void Bonus_WorkedExampleInCircularM()
    {
        // Circular M section G example: 948,000 a year paid monthly, 1 exemption, 350,000 bonus in March. The bonus is 0.09 x 183,850 + 0.05 x 166,150 = 24,854.00.
        // January and February withheld FICA of 6,043.50 each, past the 2,000, so March's regular tax is 79,000 - 367 = 78,633 x 12 = 943,596 x 5% = 47,179.80 / 12 = 3,931.65. Total 28,785.65.
        Assert.Equal(28785.65m, Tax(79000m, 12, Form(1), bonus: 350000m, ficaBefore: 12087.00m));
    }

    [Fact]
    public void Bonus_OnItsOwnCheck_WorkedExampleInCircularM()
    {
        // The same example paid in its own run after the month's 79,000: 948,000 - 2,000 FICA - 4,400 + 350,000 is 183,850 over 1,107,750, so 0.09 x 183,850 + 0.05 x 166,150 = 24,854.00.
        decimal tax = Ma.Withhold(new UsStateWithholdingInput(Rates(), 0m, 350000m, 12, new DateTime(2026, 7, 15), Form(1), new UsW4(),
            0m, 0m, 0m, 0m, true, "MA", 0m, 12087.00m, EarlierRegularWages: 79000m));
        Assert.Equal(24854.00m, tax);
    }

    [Fact]
    public void Bonus_UnderTheThreshold_IsFivePercent()
    {
        // Annualized regular 52,000 - FICA 153.00 x 26 = 3,978 held to 2,000 - 4,400 = 45,600; plus 1,000 = 46,600 is under 1,107,750, so the bonus is 5% = 50.00. Regular 83.90. Total 133.90.
        Assert.Equal(133.90m, Tax(2000m, 26, Form(1), bonus: 1000m));
    }

    [Fact]
    public void Bonus_AllAboveTheThreshold_IsNinePercent()
    {
        // Earlier bonuses 2,000,000 already exceed the threshold, so all of the 100,000 bonus is 9% = 9,000.00 (the other leg 5,000 + 4% x 992,250 is larger).
        Assert.Equal(9000.00m, Tax(0m, 26, Form(0), bonus: 100000m, priorBonus: 2000000m));
    }

    [Fact]
    public void Bonus_HasNoExemptionOrHeadOfHouseholdReduction()
    {
        // 100,000 bonus, no regular wages: 5% = 5,000.00 even with 5 exemptions and head of household
        Assert.Equal(5000.00m, Tax(0m, 26, Form(5, hoh: true), bonus: 100000m));
    }

    [Fact]
    public void Edition2027_CarriesTheSameFormula()
    {
        UsStateRates r = Rates("2027-01");
        Assert.True(r.CarriedForward);
        Assert.Equal(1107750m, r.Formula<MaFormula>().SurtaxThreshold);
        Assert.Equal(15000m, r.Unemployment.WageBase);
        Assert.Equal(192300m, r.Programs.Single(p => p.Code == "PFML").WageBase);
    }

    [Fact]
    public void Engine_MassachusettsPay_ShowsStateUnemploymentCrossingTheWageBase_AndPrograms()
    {
        // Biweekly 2,000, 1 exemption, no Social Security or Medicare earlier: state tax 83.90 (see Biweekly_OneExemption). 30 employees, so the PFML employer share applies.
        // Unemployment: 15,000 - 14,500 earlier = 500 taxable x 2.42% = 12.10, employer only.
        // PFML: 184,500 - 183,500 earlier = 1,000 taxable; employee 0.46% = 4.60, employer 0.42% = 4.20.
        // EMAC: 15,000 - 14,500 earlier = 500 taxable at the default 0 rate, so 0.00 until the owner types the company's rate.
        Employee employee = UsEngineTestData.Employee("MA");
        employee.Us!.StateForm = Form(1);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = "sui:MA", TaxableWages = 14500m, Withheld = 0m },
                new UsTaxAmount { Code = "program:MA:PFML", TaxableWages = 183500m, Withheld = 0m },
                new UsTaxAmount { Code = "program:MA:EMAC", TaxableWages = 14500m, Withheld = 0m },
            ],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 2000m, yearToDate: ytd, employeeCount: 30));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:MA");
        Assert.Equal(83.90m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:MA");
        Assert.Equal(500m, sui.TaxableWages);
        Assert.Equal(12.10m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        UsTaxLine pfml = Assert.Single(result.Taxes, t => t.Code == "program:MA:PFML");
        Assert.Equal(1000m, pfml.TaxableWages);
        Assert.Equal(4.60m, pfml.Employee);
        Assert.Equal(4.20m, pfml.Employer);
        UsTaxLine emac = Assert.Single(result.Taxes, t => t.Code == "program:MA:EMAC");
        Assert.Equal(500m, emac.TaxableWages);
        Assert.Equal(0m, emac.Employee);
        Assert.Equal(0m, emac.Employer);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void Emac_ExemptsEmployersWithFewerThanSixEmployees(string edition)
    {
        var emac = UsTestEditions.Load(edition).States["MA"].SelectMany(v => v.Programs).Where(p => p.Code == "EMAC").ToList();

        Assert.NotEmpty(emac);
        Assert.All(emac, p => Assert.Equal(6, p.EmployerExemptUnder));
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(6, 170)]
    public void Engine_Emac_IsChargedFromSixEmployees(int employees, int expectedCents)
    {
        // 500 of wages at the company's 0.34% rate is 1.70; below six employees the state charges nothing.
        Employee employee = UsEngineTestData.Employee("MA");
        employee.Us!.StateForm = Form(1);
        var setup = new UsPayrollSetup { States = [new UsStateAccount { State = "MA", ProgramEmployerRates = { ["EMAC"] = 0.0034m } }] };

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 500m, setup: setup, employeeCount: employees));

        Assert.Equal(expectedCents / 100m, Assert.Single(result.Taxes, t => t.Code == "program:MA:EMAC").Employer);
    }

    [Fact]
    public void Engine_SocialSecurityAndMedicareEarlierThisYearPastTwoThousand_DeductsNothingMore()
    {
        // Earlier this year 28,000 of wages withheld 1,736.00 + 406.00 = 2,142.00, past the 2,000; biweekly 2,000, 1 exemption: 2,000 - 169 = 1,831 x 5% = 91.55
        Employee employee = UsEngineTestData.Employee("MA");
        employee.Us!.StateForm = Form(1);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes =
            [
                new UsTaxAmount { Code = UsTaxCodes.SocialSecurity, TaxableWages = 28000m, Withheld = 1736.00m },
                new UsTaxAmount { Code = UsTaxCodes.Medicare, TaxableWages = 28000m, Withheld = 406.00m },
            ],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load(), 2000m, yearToDate: ytd));

        Assert.Equal(91.55m, Assert.Single(result.Taxes, t => t.Code == "state:MA").Employee);
    }

    [Fact]
    public void Engine_ABonusOnTheCheck_DeductsOnlyTheSocialSecurityAndMedicareOnTheRegularWages()
    {
        // Biweekly 2,000 + 1,000 bonus, 1 exemption: FICA on the regular 2,000 is 124.00 + 29.00 = 153.00, so the regular tax is 83.90.
        // Bonus: 52,000 - 2,000 - 4,400 = 45,600 + 1,000 is under 1,107,750, so 5% = 50.00. Total 133.90.
        Employee employee = UsEngineTestData.Employee("MA");
        employee.Us!.StateForm = Form(1);

        UsPayResult result = new UsPayrollEngine().Calculate(UsEngineTestData.Input(employee, UsTestEditions.Load(), 2000m, bonus: 1000m));

        Assert.Equal(133.90m, Assert.Single(result.Taxes, t => t.Code == "state:MA").Employee);
    }
}
