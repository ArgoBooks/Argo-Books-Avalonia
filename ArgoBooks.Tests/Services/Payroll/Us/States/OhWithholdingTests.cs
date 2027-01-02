using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Ohio's guide has no worked examples, so every figure is hand arithmetic on the Optional Computer Formula:
// TW = wages x PP - 650 x exemptions; yearly tax = base + (TW - over) x rate; withholding = yearly tax / PP, to the cent.
// From August 1, 2026: 1.6% to 26,050; 416.80 + 2.99% to 100,000; 2,627.91 + 3.4% above. Before that: 1.775%, 462.39 + 2.99%, 2,673.50 + 3.64%.
public class OhWithholdingTests
{
    private static readonly DateTime August = new(2026, 8, 14);

    private static UsStateForm Form(int self = 1, int spouse = 0, int dependents = 0, params string[] on)
    {
        var form = new UsStateForm();
        form.Fields["yourExemption"] = self.ToString();
        form.Fields["spouseExemption"] = spouse.ToString();
        form.Fields["dependents"] = dependents.ToString();
        foreach (string key in on)
        {
            form.Fields[key] = "true";
        }

        return form;
    }

    private static decimal Withhold(decimal wages, int periods, UsStateForm form, decimal supplemental = 0m, DateTime? payDate = null,
        string edition = "2026-07", bool resident = true, string home = "OH")
    {
        DateTime date = payDate ?? August;
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("OH", date)!;
        return new OhWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, date, form, new UsW4(), 0m, 0m, 0m, 0m, resident, home));
    }

    [Fact]
    public void IsImplementedAndKnowsItsState()
    {
        var oh = new OhWithholding();
        Assert.True(oh.IsImplemented);
        Assert.Equal("OH", oh.State);
    }

    [Fact]
    public void Weekly_OneExemption_SecondBracket()
    {
        // TW 52,000 - 650 = 51,350; (51,350 - 26,050) x 2.99% = 756.47; + 416.80 = 1,173.27; / 52 = 22.5629.
        Assert.Equal(22.56m, Withhold(1000m, 52, Form()));
    }

    [Fact]
    public void Biweekly_OneExemption_SecondBracket()
    {
        // TW 51,350 as above, 1,173.27 / 26 = 45.1258.
        Assert.Equal(45.13m, Withhold(2000m, 26, Form()));
    }

    [Fact]
    public void Biweekly_NoCertificate_ClaimsZeroExemptions()
    {
        // TW 52,000; 25,950 x 2.99% = 775.905; + 416.80 = 1,192.705; / 26 = 45.8733.
        Assert.Equal(45.87m, Withhold(2000m, 26, new UsStateForm()));
    }

    [Fact]
    public void Monthly_ThreeExemptions_SelfSpouseAndDependent()
    {
        // TW 60,000 - 3 x 650 = 58,050; 32,000 x 2.99% = 956.80; + 416.80 = 1,373.60; / 12 = 114.4667.
        Assert.Equal(114.47m, Withhold(5000m, 12, Form(1, 1, 1)));
    }

    [Fact]
    public void SemiMonthly_TwoExemptions()
    {
        // TW 96,000 - 1,300 = 94,700; 68,650 x 2.99% = 2,052.635; + 416.80 = 2,469.435; / 24 = 102.8931.
        Assert.Equal(102.89m, Withhold(4000m, 24, Form(1, 1)));
    }

    [Fact]
    public void Daily_TwoHundredAndSixtyPeriods()
    {
        // 260 periods: TW 52,000 - 650 = 51,350; 1,173.27 / 260 = 4.5126.
        Assert.Equal(4.51m, Withhold(200m, 260, Form()));
    }

    [Fact]
    public void Weekly_LowWage_FirstBracketOnly()
    {
        // TW 400 x 52 - 650 = 20,150, under 26,050: 20,150 x 1.6% = 322.40; / 52 = 6.20.
        Assert.Equal(6.20m, Withhold(400m, 52, Form()));
    }

    [Fact]
    public void Weekly_WageCoveredByTheExemption_WithholdsNothing()
    {
        // 12 x 52 = 624 is less than the 650 exemption, so the taxable wage is below zero.
        Assert.Equal(0m, Withhold(12m, 52, Form()));
    }

    [Fact]
    public void Biweekly_TopBracket()
    {
        // TW 130,000 - 650 = 129,350; 29,350 x 3.4% = 997.90; + 2,627.91 = 3,625.81; / 26 = 139.4542.
        Assert.Equal(139.45m, Withhold(5000m, 26, Form()));
    }

    [Fact]
    public void Biweekly_SupplementalPayIsWithheldWithTheRegularWages()
    {
        // 2,000 + 1,000 = 3,000; TW 78,000 - 650 = 77,350; 51,300 x 2.99% = 1,533.87; + 416.80 = 1,950.67; / 26 = 75.0258.
        Assert.Equal(75.03m, Withhold(2000m, 26, Form(), supplemental: 1000m));
    }

    [Fact]
    public void BeforeAugust_UsesTheOctober2025Rates()
    {
        // July 15: TW 51,350; 25,300 x 2.99% = 756.47; + 462.39 = 1,218.86; / 52 = 23.4396.
        Assert.Equal(23.44m, Withhold(1000m, 52, Form(), payDate: new DateTime(2026, 7, 15)));
    }

    [Fact]
    public void BeforeAugust_FirstBracketRate()
    {
        // July 15: TW 20,150 x 1.775% = 357.6625; / 52 = 6.8782.
        Assert.Equal(6.88m, Withhold(400m, 52, Form(), payDate: new DateTime(2026, 7, 15)));
    }

    [Fact]
    public void August1_IsTheFirstDayOnTheNewRates()
    {
        // 2026-07-31 still uses 1.775%; 2026-08-01 uses 1.6%: 20,150 x 1.6% = 322.40 / 52 = 6.20.
        Assert.Equal(6.88m, Withhold(400m, 52, Form(), payDate: new DateTime(2026, 7, 31)));
        Assert.Equal(6.20m, Withhold(400m, 52, Form(), payDate: new DateTime(2026, 8, 1)));
    }

    [Fact]
    public void Edition2027_CarriesForwardTheAugust2026Formula()
    {
        UsStateRates rates = UsTestEditions.Load("2027-01").StateFor("OH", new DateTime(2027, 2, 5))!;
        Assert.True(rates.CarriedForward);
        // Same as the biweekly case: 1,173.27 / 26 = 45.13.
        Assert.Equal(45.13m, Withhold(2000m, 26, Form(), payDate: new DateTime(2027, 2, 5), edition: "2027-01"));
    }

    [Theory]
    [InlineData("militaryResidentOutsideOhio")]
    [InlineData("militaryNonresident")]
    [InlineData("militarySpouse")]
    [InlineData("statutoryExempt")]
    public void IT4SectionIIIWaiver_WithholdsNothing(string box)
    {
        Assert.Equal(0m, Withhold(2000m, 26, Form(on: box), resident: false, home: "PA"));
    }

    [Fact]
    public void TheReciprocityBox_IsLeftToTheEnginesReciprocityRule()
    {
        // Same as the biweekly case: 1,173.27 / 26 = 45.13.
        Assert.Equal(45.13m, Withhold(2000m, 26, Form(on: "reciprocityResident"), resident: false, home: "PA"));
        Assert.True(new OhWithholding().ClaimsReciprocity(Form(on: "reciprocityResident")));
        Assert.False(new OhWithholding().ClaimsReciprocity(Form(on: "militarySpouse")));
    }

    [Fact]
    public void ANonresidentWithoutAWaiver_IsWithheldLikeAnyone()
    {
        Assert.Equal(45.13m, Withhold(2000m, 26, Form(), resident: false, home: "IL"));
    }

    [Fact]
    public void FormFields_FollowTheIT4()
    {
        string[] keys = new OhWithholding().FormFields.Select(f => f.Key).ToArray();
        Assert.Equal(
            ["yourExemption", "spouseExemption", "dependents", "reciprocityResident", "militaryResidentOutsideOhio", "militaryNonresident", "militarySpouse", "statutoryExempt"],
            keys);
    }

    [Fact]
    public void OhioFile_ListsItsFiguresAndReciprocity()
    {
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor("OH", August)!;
        Assert.Equal(9000m, rates.Unemployment.WageBase);
        Assert.Equal(0.0285m, rates.Unemployment.NewEmployerRate);
        Assert.Equal(20, rates.NewHire.Days);
        Assert.Equal(["IN", "KY", "MI", "PA", "WV"], rates.Reciprocity);
        Assert.Empty(rates.Programs);
    }

    [Fact]
    public void ThroughTheEngine_ShowsStateAndUnemploymentCrossingTheBase()
    {
        // Biweekly 2,000, one exemption: 45.13, plus 5.00 extra withholding = 50.13.
        // Unemployment: 9,000 - 8,800 = 200 taxable x 2.85% = 5.70 employer. Social Security 2,000 x 6.2% = 124.00; Medicare x 1.45% = 29.00.
        UsPayrollRateTable edition = UsTestEditions.Load("2026-07");
        var engine = new UsPayrollEngine(new FakeStates(new OhWithholding()));
        var us = new UsEmployee { StateForm = Form() };
        us.StateForm.AdditionalWithholding = 5m;
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["sui:OH"] = 8800m } };
        var input = new UsPayInput(UsEngineTestData.Employee("OH", us: us), new UsPayAmounts(2000m, 0m, 0m, 0m, 0m, 0m), August, 26, null, edition, ytd, 5, 0m);

        UsPayResult result = engine.Calculate(input);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:OH");
        Assert.Equal(50.13m, state.Employee);
        Assert.Equal(2000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:OH");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.70m, sui.Employer);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
