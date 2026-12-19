using Xunit;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

public class AzWithholdingTests
{
    private static readonly AzWithholding Az = new();

    private static UsStateRates Rates(string edition) =>
        UsTestEditions.Load(edition).StateFor("AZ", edition == "2026-07" ? new DateTime(2026, 7, 15) : new DateTime(2027, 1, 15))!;

    private static UsStateForm Form(string? percentage = null, bool wec = false)
    {
        var form = new UsStateForm();
        if (percentage != null)
        {
            form.Fields["percentage"] = percentage;
        }

        if (wec)
        {
            form.Fields["wec"] = "true";
        }

        return form;
    }

    private static decimal W(UsStateForm form, decimal wages, int periods = 26, decimal supplemental = 0m, bool resident = true, string home = "AZ", string edition = "2026-07") =>
        Az.Withhold(new UsStateWithholdingInput(Rates(edition), wages, supplemental, periods, new DateTime(2026, 7, 15), form,
            new UsW4(), 0m, 0m, 0m, 0m, resident, home));

    // Instructions for Form A-4: withholding is the elected percentage of gross taxable wages; no form means 2.0%.

    [Fact]
    public void NoForm_WithholdsTheDefault2Percent_A4InstructionsDefaultRate()
    {
        // 1,000.00 x 2.0% = 20.00.
        Assert.Equal(20.00m, W(Form(), 1000m, 52));
    }

    [Theory]
    [InlineData("0.5", 1000.00, 5.00)]
    [InlineData("1.0", 1000.00, 10.00)]
    [InlineData("1.5", 1000.00, 15.00)]
    [InlineData("2.0", 1000.00, 20.00)]
    [InlineData("2.5", 1000.00, 25.00)]
    [InlineData("3.0", 1000.00, 30.00)]
    [InlineData("3.5", 1000.00, 35.00)]
    public void EachBoxOnLine1_WithholdsThatPercentOfGrossTaxableWages_A4Line1(string box, double wages, double expected)
    {
        // Hand arithmetic: 1,000 x the percentage shown on Form A-4.
        Assert.Equal((decimal)expected, W(Form(box), (decimal)wages, 26));
    }

    [Fact]
    public void Weekly_2_5Percent_OfOneThousandTwoHundredFiftyDollars_A4Line1()
    {
        // 1,250.00 x 2.5% = 31.25.
        Assert.Equal(31.25m, W(Form("2.5"), 1250m, 52));
    }

    [Fact]
    public void Biweekly_1_5Percent_RoundsToTheCent_A4Line1()
    {
        // 1,234.56 x 1.5% = 18.5184 -> 18.52.
        Assert.Equal(18.52m, W(Form("1.5"), 1234.56m, 26));
    }

    [Fact]
    public void Monthly_3_5Percent_OfAFourThousandDollarSalary_A4Line1()
    {
        // 4,000.00 x 3.5% = 140.00.
        Assert.Equal(140.00m, W(Form("3.5"), 4000m, 12));
    }

    [Fact]
    public void Semimonthly_3Percent_A4Line1()
    {
        // 2,333.33 x 3.0% = 69.9999 -> 70.00.
        Assert.Equal(70.00m, W(Form("3.0"), 2333.33m, 24));
    }

    [Fact]
    public void HalfCentRoundsAwayFromZero_A4Line1()
    {
        // 5.00 x 0.5% = 0.025 -> 0.03.
        Assert.Equal(0.03m, W(Form("0.5"), 5m, 52));
    }

    [Fact]
    public void WageTooLowToWithhold_IsZero()
    {
        Assert.Equal(0m, W(Form("2.5"), 0m, 26));
        Assert.Equal(0m, W(Form("2.5"), -10m, 26));
    }

    [Fact]
    public void TopWage_HasNoBracketsSoItIsTheSamePercent_A4Line1()
    {
        // 250,000.00 x 3.5% = 8,750.00.
        Assert.Equal(8750.00m, W(Form("3.5"), 250000m, 12));
    }

    [Fact]
    public void Bonus_IsWithheldAtTheSamePercentAsRegularPay_A4Line1()
    {
        // (1,000 + 2,000) x 2.5% = 75.00.
        Assert.Equal(75.00m, W(Form("2.5"), 1000m, 26, supplemental: 2000m));
    }

    [Fact]
    public void AnUnknownPercentage_FallsBackToTheDefault_A4InstructionsDefaultRate()
    {
        // 4.0 is not a box on the form, so 2.0%: 500 x 2.0% = 10.00.
        Assert.Equal(10.00m, W(Form("4.0"), 500m, 26));
    }

    // Withholding page: residents of California, Indiana, Oregon and Virginia working in Arizona may file Form WEC.

    [Theory]
    [InlineData("CA")]
    [InlineData("IN")]
    [InlineData("OR")]
    [InlineData("VA")]
    public void NonresidentFromAListedState_WithAWecCertificate_HasNothingWithheld(string home)
    {
        Assert.Equal(0m, W(Form("2.0", wec: true), 1000m, 26, resident: false, home: home));
    }

    [Fact]
    public void NonresidentFromAListedState_WithoutAWecCertificate_IsWithheld()
    {
        // 1,000 x 2.0% = 20.00.
        Assert.Equal(20.00m, W(Form("2.0"), 1000m, 26, resident: false, home: "CA"));
    }

    [Fact]
    public void NonresidentFromAnUnlistedState_WithAWecCertificate_IsStillWithheld()
    {
        Assert.Equal(20.00m, W(Form("2.0", wec: true), 1000m, 26, resident: false, home: "NY"));
    }

    [Fact]
    public void Resident_WithAWecCertificate_IsStillWithheld()
    {
        Assert.Equal(20.00m, W(Form("2.0", wec: true), 1000m, 26, resident: true, home: "AZ"));
    }

    // Certificate fields.

    [Fact]
    public void FormFields_AreThePercentageChoiceInTheOrderOfTheForm_AndTheWecBox()
    {
        UsStateFormField percentage = Az.FormFields[0];
        Assert.Equal("percentage", percentage.Key);
        // The blank first choice is "no Form A-4", which the employee window saves as no answer, so the 2.0% default applies.
        Assert.Equal(["", "0.5", "1.0", "1.5", "2.0", "2.5", "3.0", "3.5"], percentage.Options!.Select(o => o.Key));
        Assert.Equal("2.0", percentage.Options![4].Key);
        Assert.Contains(Az.FormFields, f => f.Key == "wec" && f.Kind == UsStateFormFieldKind.Toggle);
    }

    // Edition data.

    [Fact]
    public void Edition2026_HasTheDesRateNoticeFigures()
    {
        UsStateRates r = Rates("2026-07");
        Assert.True(r.HasIncomeTax);
        Assert.Equal(8000m, r.Unemployment.WageBase);
        Assert.Equal(0.02m, r.Unemployment.NewEmployerRate);
        Assert.Equal(20, r.NewHire.Days);
        Assert.False(r.CarriedForward);
        Assert.Empty(r.Programs);
    }

    [Fact]
    public void Edition2027_RepeatsTheRules_AsCarriedForward()
    {
        UsStateRates r = Rates("2027-01");
        Assert.True(r.CarriedForward);
        Assert.Equal(8000m, r.Unemployment.WageBase);
        Assert.Equal(25.00m, W(Form("2.5"), 1000m, 26, edition: "2027-01"));
    }

    [Fact]
    public void Engine_ArizonaPay_ShowsStateUnemploymentCrossingTheWageBase_AndNoProgramLine()
    {
        // Biweekly 3,000 at 2.5% = 75.00. Unemployment: 8,000 - 7,000 earlier = 1,000 taxable x 2.00% = 20.00, employer only.
        // Social Security 3,000 x 6.2% = 186.00, Medicare 3,000 x 1.45% = 43.50.
        var us = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = Form("2.5") };
        Employee employee = UsEngineTestData.Employee("AZ", us: us);
        employee.EarlierThisYear = new EarlierThisYear
        {
            Year = 2026,
            PaidThrough = new DateTime(2026, 6, 30),
            UsTaxes = [new UsTaxAmount { Code = "sui:AZ", TaxableWages = 7000m, Withheld = 0m }],
        };
        var data = new CompanyData();
        data.Employees.Add(employee);
        UsYearToDate ytd = UsYearToDate.For(data, employee, UsEngineTestData.PayDate, null);

        UsPayResult result = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(employee, UsTestEditions.Load(), 3000m, yearToDate: ytd));

        UsTaxLine state = Assert.Single(result.Taxes, t => t.Code == "state:AZ");
        Assert.Equal(75.00m, state.Employee);
        Assert.Equal(3000m, state.TaxableWages);
        UsTaxLine sui = Assert.Single(result.Taxes, t => t.Code == "sui:AZ");
        Assert.Equal(1000m, sui.TaxableWages);
        Assert.Equal(20.00m, sui.Employer);
        Assert.Equal(0m, sui.Employee);
        Assert.Equal(186.00m, Assert.Single(result.Taxes, t => t.Code == "social-security").Employee);
        Assert.Equal(43.50m, Assert.Single(result.Taxes, t => t.Code == "medicare").Employee);
        Assert.DoesNotContain(result.Taxes, t => t.Code.StartsWith("program:AZ"));
    }

    [Fact]
    public void Engine_ExtraAmountOnLine1_IsAddedToThePercentage_AndTheZeroElectionWithholdsNothing()
    {
        // 1,000 x 1.0% = 10.00 + 5.00 extra = 15.00; the zero election (Exempt) gives no state tax at all.
        var extra = new UsStateForm { AdditionalWithholding = 5m };
        extra.Fields["percentage"] = "1.0";
        var withExtra = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = extra };
        UsPayResult a = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(UsEngineTestData.Employee("AZ", us: withExtra), UsTestEditions.Load(), 1000m));
        Assert.Equal(15.00m, Assert.Single(a.Taxes, t => t.Code == "state:AZ").Employee);

        var zero = new UsStateForm { Exempt = true };
        var zeroed = new UsEmployee { W4 = new UsW4 { Exempt = true }, StateForm = zero };
        UsPayResult b = new UsPayrollEngine().Calculate(
            UsEngineTestData.Input(UsEngineTestData.Employee("AZ", us: zeroed), UsTestEditions.Load(), 1000m));
        Assert.Equal(0m, Assert.Single(b.Taxes, t => t.Code == "state:AZ").Employee);
    }
}
