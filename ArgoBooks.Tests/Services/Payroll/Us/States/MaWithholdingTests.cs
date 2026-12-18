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

// Circular M 2026 percentage method: wages - FICA (7.65%, at most 2,000 a year) - exemption factors, annualized, 5% up to 1,107,750 and 9% above, then the head of household and blindness reductions.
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

    private static decimal Tax(decimal wages, int periods, UsStateForm form, decimal bonus = 0m, decimal priorBonus = 0m, bool resident = true, string home = "MA") =>
        Ma.Withhold(new UsStateWithholdingInput(Rates(), wages, bonus, periods, new DateTime(2026, 7, 15),
            form, new UsW4(), 0m, 0m, 0m, priorBonus, resident, home));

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

    // Circular M weekly wage-bracket table, 0 exemptions column, row midpoints: 155 -> 7.16, 165 -> 7.62, and the 500 to 510 row (midpoint 505) -> 23.33.
    [Theory]
    [InlineData(155, 7.16)]
    [InlineData(165, 7.62)]
    [InlineData(505, 23.33)]
    public void WeeklyTable_ZeroExemptionsColumn(decimal wages, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Tax(wages, 52, Form(0)));

    [Fact]
    public void Biweekly_OneExemption_Step1To5()
    {
        // 2,000 - FICA min(153.00, 2,000/26 = 76.9231) - exemption 38 + 131 = 169 = 1,754.0769 x 5% = 87.7038
        Assert.Equal(87.70m, Tax(2000m, 26, Form(1)));
    }

    [Fact]
    public void Weekly_TwoExemptions()
    {
        // FICA cap 2,000/52 = 38.4615; exemption 19 x 2 + 66 = 104; 1,000 - 38.4615 - 104 = 857.5385 x 5% = 42.8769
        Assert.Equal(42.88m, Tax(1000m, 52, Form(2)));
    }

    [Fact]
    public void Semimonthly_ThreeExemptions()
    {
        // FICA cap 2,000/24 = 83.3333; exemption 42 x 3 + 141 = 267; 3,000 - 83.3333 - 267 = 2,649.6667 x 5% = 132.4833
        Assert.Equal(132.48m, Tax(3000m, 24, Form(3)));
    }

    [Fact]
    public void Monthly_FiveExemptions_OnePersonalFourSpouse()
    {
        // FICA cap 2,000/12 = 166.6667; exemption 83 x 5 + 284 = 699; 6,000 - 166.6667 - 699 = 5,134.3333 x 5% = 256.7167
        Assert.Equal(256.72m, Tax(6000m, 12, Form(5)));
    }

    [Fact]
    public void Daily_OneExemption()
    {
        // FICA cap 2,000/260 = 7.6923; exemption 3 x 1 + 9 = 12; 200 - 7.6923 - 12 = 180.3077 x 5% = 9.0154
        Assert.Equal(9.02m, Tax(200m, 260, Form(1)));
    }

    [Fact]
    public void QuarterlyPeriod_UsesTheAnnualFactorsDividedByPeriods()
    {
        // Annual factor 1,000 + 3,400 = 4,400 / 4 = 1,100; FICA cap 2,000/4 = 500; 10,000 - 500 - 1,100 = 8,400 x 5% = 420.00
        Assert.Equal(420.00m, Tax(10000m, 4, Form(1)));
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
        // Weekly 1 exemption, 154: FICA 154 x 7.65% = 11.781; 154 - 11.781 - 85 = 57.219 x 5% = 2.86095
        Assert.Equal(2.86m, Tax(154m, 52, Form(1)));
    }

    [Fact]
    public void WageBelowTheMinimum_WithNoExemptions_IsStillWithheld()
    {
        // Weekly 0 exemptions, 150: FICA 11.475; 138.525 x 5% = 6.92625
        Assert.Equal(6.93m, Tax(150m, 52, Form(0)));
    }

    [Fact]
    public void HeadOfHousehold_SubtractsTheWeeklyReduction()
    {
        // 600 - 38.4615 = 561.5385 x 5% = 28.0769; less 2.31 = 25.7669
        Assert.Equal(25.77m, Tax(600m, 52, Form(0, hoh: true)));
    }

    [Fact]
    public void BlindEmployeeAndBlindSpouse_SubtractTheReductionForEach()
    {
        // 28.0769 - 2 x 2.12 = 23.8369
        Assert.Equal(23.84m, Tax(600m, 52, Form(0, blind: true, spouseBlind: true)));
    }

    [Fact]
    public void HeadOfHouseholdAndBlind_SubtractBothReductions()
    {
        // 28.0769 - 2.31 - 2.12 = 23.6469
        Assert.Equal(23.65m, Tax(600m, 52, Form(0, hoh: true, blind: true)));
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
        // (30,000 - 38.4615) x 52 = 1,558,000; 5% x 1,107,750 = 55,387.50 + 9% x 450,250 = 40,522.50 = 95,910.00; / 52 = 1,844.4231
        Assert.Equal(1844.42m, Tax(30000m, 52, Form(0)));
    }

    [Fact]
    public void FullTimeStudentBox_WithholdsNothing() =>
        Assert.Equal(0m, Tax(2000m, 26, Form(1, student: true), bonus: 500m));

    [Fact]
    public void MsrraBox_WithholdsNothing() =>
        Assert.Equal(0m, Tax(2000m, 26, Form(1, msrra: true)));

    [Fact]
    public void Nonresident_IsWithheldTheSameWay() =>
        Assert.Equal(87.70m, Tax(2000m, 26, Form(1), resident: false, home: "NH"));

    [Fact]
    public void Bonus_WorkedExampleInCircularM()
    {
        // Circular M section G example: 948,000 a year paid monthly, 1 exemption, 350,000 bonus. The bonus is 0.09 x 183,850 + 0.05 x 166,150 = 24,854.00.
        // Regular tax monthly: 79,000 - 166.6667 - 367 = 78,466.3333 x 12 = 941,596.00 x 5% = 47,079.80 / 12 = 3,923.3167. Total 28,777.3167.
        Assert.Equal(28777.32m, Tax(79000m, 12, Form(1), bonus: 350000m));
    }

    [Fact]
    public void Bonus_UnderTheThreshold_IsFivePercent()
    {
        // Annualized regular 52,000 - 2,000 - 4,400 = 45,600; plus 1,000 = 46,600 is under 1,107,750, so the bonus is 5% = 50.00. Regular 87.7038. Total 137.7038.
        Assert.Equal(137.70m, Tax(2000m, 26, Form(1), bonus: 1000m));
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
        // Biweekly 2,000, 1 exemption: state tax 87.70 (see Biweekly_OneExemption). 30 employees, so the PFML employer share applies.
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
        Assert.Equal(87.70m, state.Employee);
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
}
