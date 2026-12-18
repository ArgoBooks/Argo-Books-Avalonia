using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

// Kentucky formula (42A003 TCF 2026): tax = ((wages x periods) - 3,360) x 3.5% / periods, to the cent.
// Kentucky has no filing status, allowances or credits on the K-4, so each case varies pay frequency and wage instead.
public class KyWithholdingTests
{
    private static readonly DateTime August = new(2026, 8, 14);

    private static UsStateForm Form(string exemption = "none")
    {
        var form = new UsStateForm();
        form.Fields["exemption"] = exemption;
        return form;
    }

    private static decimal Withhold(decimal wages, int periods, UsStateForm? form = null, decimal supplemental = 0m, string edition = "2026-07",
        bool resident = true, string home = "KY")
    {
        UsStateRates rates = UsTestEditions.Load(edition).StateFor("KY", August)!;
        return new KyWithholding().Withhold(new UsStateWithholdingInput(
            rates, wages, supplemental, periods, August, form ?? new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, resident, home));
    }

    [Fact]
    public void IsImplementedAndKnowsItsState()
    {
        var ky = new KyWithholding();
        Assert.True(ky.IsImplemented);
        Assert.Equal("KY", ky.State);
    }

    [Fact]
    public void GuideExample_Monthly_3270()
    {
        // Guide: 3,270 x 12 = 39,240; - 3,360 = 35,880; x 3.5% = 1,255.80; / 12 = 104.65.
        Assert.Equal(104.65m, Withhold(3270m, 12));
    }

    [Fact]
    public void GuideExample_Biweekly_1500()
    {
        // 1,500 x 26 = 39,000; - 3,360 = 35,640; x 3.5% = 1,247.40; / 26 = 47.9769. The guide prints "$47", cut off; the monthly example and the tables use cents.
        Assert.Equal(47.98m, Withhold(1500m, 26));
    }

    [Fact]
    public void Weekly_Table_1000To1010_MidpointWage()
    {
        // Weekly table row 1000-1010 shows 32.91; 1,005 x 52 = 52,260; - 3,360 = 48,900; x 3.5% = 1,711.50; / 52 = 32.9135.
        Assert.Equal(32.91m, Withhold(1005m, 52));
    }

    [Fact]
    public void Weekly_Table_60To70_FirstRowThatWithholds()
    {
        // Weekly table row 60-70 shows 0.01; 65 x 52 = 3,380; - 3,360 = 20; x 3.5% = 0.70; / 52 = 0.01346.
        Assert.Equal(0.01m, Withhold(65m, 52));
    }

    [Fact]
    public void Weekly_WageUnderTheStandardDeduction_WithholdsNothing()
    {
        // 60 x 52 = 3,120, below the 3,360 deduction; the table's 0-60 rows are blank.
        Assert.Equal(0m, Withhold(60m, 52));
    }

    [Fact]
    public void Monthly_ExactlyTheStandardDeduction_WithholdsNothing()
    {
        // 280 x 12 = 3,360; taxable 0.
        Assert.Equal(0m, Withhold(280m, 12));
    }

    [Fact]
    public void SemiMonthly_Table_3240To3260()
    {
        // Semi-monthly table row 3240-3260 shows 108.85; 3,250 x 24 = 78,000; - 3,360 = 74,640; x 3.5% = 2,612.40; / 24 = 108.85.
        Assert.Equal(108.85m, Withhold(3250m, 24));
    }

    [Fact]
    public void Biweekly_TopBracketWage_FlatRateStillApplies()
    {
        // 5,000 x 26 = 130,000; - 3,360 = 126,640; x 3.5% = 4,432.40; / 26 = 170.4769.
        Assert.Equal(170.48m, Withhold(5000m, 26));
    }

    [Fact]
    public void Biweekly_SupplementalPayIsWithheldWithTheRegularWages()
    {
        // 1,500 + 500 = 2,000; x 26 = 52,000; - 3,360 = 48,640; x 3.5% = 1,702.40; / 26 = 65.4769. Bonuses are "Required" on the guide's chart, with no separate rate.
        Assert.Equal(65.48m, Withhold(1500m, 26, supplemental: 500m));
    }

    [Fact]
    public void Daily_365Periods()
    {
        // Daily table row 100-102 shows 3.21; 101 x 365 = 36,865; - 3,360 = 33,505; x 3.5% = 1,172.675; / 365 = 3.2128.
        Assert.Equal(3.21m, Withhold(101m, 365));
    }

    [Fact]
    public void ExemptionBoxes_WithholdNothing()
    {
        Assert.Equal(0m, Withhold(2000m, 26, Form("noLiability")));
        Assert.Equal(0m, Withhold(2000m, 26, Form("fortCampbell"), resident: false, home: "TN"));
        Assert.Equal(0m, Withhold(2000m, 26, Form("militarySpouse"), resident: false, home: "TN"));
    }

    [Fact]
    public void ReciprocalBox_IsLeftToTheEnginesReciprocityRule()
    {
        // 2,000 x 26 = 52,000; - 3,360 = 48,640; x 3.5% = 1,702.40; / 26 = 65.4769.
        Assert.Equal(65.48m, Withhold(2000m, 26, Form("reciprocal"), resident: false, home: "OH"));
        Assert.True(new KyWithholding().ClaimsReciprocity(Form("reciprocal")));
        Assert.False(new KyWithholding().ClaimsReciprocity(Form("fortCampbell")));
    }

    [Fact]
    public void NonresidentFromAnotherState_IsWithheldNormally()
    {
        Assert.Equal(65.48m, Withhold(2000m, 26, resident: false, home: "TN"));
    }

    [Fact]
    public void FormFields_FollowTheK4()
    {
        var field = Assert.Single(new KyWithholding().FormFields);
        Assert.Equal("exemption", field.Key);
        Assert.Equal(UsStateFormFieldKind.Choice, field.Kind);
        Assert.Equal(["none", "noLiability", "fortCampbell", "militarySpouse", "reciprocal"], field.Options!.Select(o => o.Key));
    }

    [Fact]
    public void StateFile_HoldsTheGuideFigures()
    {
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor("KY", August)!;
        Assert.True(rates.HasIncomeTax);
        Assert.Equal(12000m, rates.Unemployment.WageBase);
        Assert.Equal(0.027m, rates.Unemployment.NewEmployerRate);
        Assert.Equal(20, rates.NewHire.Days);
        Assert.Equal(["IL", "IN", "MI", "OH", "VA", "WI", "WV"], rates.Reciprocity.Order());
        Assert.Empty(rates.Programs);
        Assert.False(rates.CarriedForward);
    }

    [Fact]
    public void StateFile_2027_HoldsThe2027Figures()
    {
        // Sources: the 2027 Employer Withholding Calculator (3,360 deduction, 3.5%) and the OUI 2027 notice (wage base 12,000, Schedule A).
        UsStateRates rates = UsTestEditions.Load("2027-01").StateFor("KY", new DateTime(2027, 2, 1))!;
        Assert.False(rates.CarriedForward);
        // Monthly 3,270: (3,270 x 12 - 3,360) x 3.5% / 12 = 104.65.
        var date = new DateTime(2027, 2, 1);
        Assert.Equal(104.65m, new KyWithholding().Withhold(new UsStateWithholdingInput(
            rates, 3270m, 0m, 12, date, new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m, true, "KY")));
        Assert.Equal(12000m, rates.Unemployment.WageBase);
        Assert.Equal(0.027m, rates.Unemployment.NewEmployerRate);
    }

    [Fact]
    public void ThroughTheEngine_ShowsStateAndUnemploymentCrossingTheBase()
    {
        // Biweekly 2,000: 65.48 (1,702.40 / 26 = 65.4769) plus 5.00 extra withholding = 70.48.
        // Unemployment: 12,000 - 11,800 = 200 taxable x 2.7% = 5.40 employer. Social Security 2,000 x 6.2% = 124.00; Medicare x 1.45% = 29.00.
        UsPayrollRateTable edition = UsTestEditions.Load("2026-07");
        var engine = new UsPayrollEngine(new FakeStates(new KyWithholding()));
        var us = new UsEmployee { StateForm = Form() };
        us.StateForm.AdditionalWithholding = 5m;
        var ytd = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["sui:KY"] = 11800m } };
        var input = new UsPayInput(UsEngineTestData.Employee("KY", us: us), new UsPayAmounts(2000m, 0m, 0m, 0m, 0m, 0m), August, 26, null, edition, ytd, 5, 0m);

        UsPayResult result = engine.Calculate(input);

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:KY");
        Assert.Equal(70.48m, state.Employee);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:KY");
        Assert.Equal(200m, sui.TaxableWages);
        Assert.Equal(5.40m, sui.Employer);
        Assert.Equal(124.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(29.00m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:"));
    }
}
