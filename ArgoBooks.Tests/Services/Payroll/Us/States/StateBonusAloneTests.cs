using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

/// <summary>A bonus on its own check, biweekly, after regular pay earlier in the period: a 500 bonus after 2,000, single, blank forms, unless a test says otherwise.</summary>
public class StateBonusAloneTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);
    private static readonly DateTime PayDate2027 = new(2027, 1, 15);

    private static decimal Bonus(string state, bool flatRateAllowed) => BonusAfter(state, new UsStateForm(), 2000m, 500m, flatRateAllowed);

    private static decimal BonusAfter(string state, UsStateForm form, decimal earlierRegularWages, decimal bonus, bool flatRateAllowed = true,
        string edition = "2026-07")
    {
        DateTime payDate = edition == "2026-07" ? PayDate : PayDate2027;
        UsStateRates rates = UsTestEditions.Load(edition).StateFor(state, payDate)!;
        IUsStateWithholding withholding = new UsStateWithholdingRegistry().For(state)!;
        return withholding.Withhold(new UsStateWithholdingInput(rates, 0m, bonus, 26, payDate, form, new UsW4(), 0m, 0m, 0m, 0m,
            true, state, EarlierRegularWages: earlierRegularWages, FlatRateAllowed: flatRateAllowed));
    }

    private static UsStateForm Form(string key, string value, string? key2 = null, string? value2 = null)
    {
        var form = new UsStateForm { Fields = { [key] = value } };
        if (key2 != null)
        {
            form.Fields[key2] = value2!;
        }

        return form;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DelawareTaxesTheBonusAsTheExtraAnnualTaxOverTheRegularPay(bool flatRateAllowed)
    {
        // Employer's Guide: 52,000 - 3,250 = 48,750 and 49,250 are both in the 5.55% band, so 500 x 5.55% = 27.75.
        Assert.Equal(27.75m, Bonus("DE", flatRateAllowed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WestVirginiaTaxesTheBonusOnTheAnnualTableAboveTheRegularPay(bool flatRateAllowed)
    {
        // IT-100.2: annual 52,000 is above 45,000 on the two-earner table, so 500 x 4.58% = 22.90, rounded to 23.
        Assert.Equal(23m, Bonus("WV", flatRateAllowed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CaliforniaAddsTheBonusToTheRegularPayAndSubtractsItsTax(bool flatRateAllowed)
    {
        // DE 44 method B: 2,500 - 219 = 2,281: 84.16 + 8.8% x 67 = 90.06; 2,000 - 219 = 1,781: 43.24 + 6.6% x 187 = 55.58; 34.48.
        Assert.Equal(34.48m, Bonus("CA", flatRateAllowed));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NorthCarolinaUsesTheFlatRateWhenItsTaxWasWithheldFromTheRegularPay(bool flatRateAllowed)
    {
        // NC-30 section 12: (2,000 - 490.38) x 4.09% = 62 of North Carolina tax on the regular pay allows the flat 500 x 4.09% = 20.45 -> 20.
        Assert.Equal(20m, Bonus("NC", flatRateAllowed));
    }

    [Fact]
    public void NorthCarolinaAddsTheBonusWhenNoNorthCarolinaTaxCameOffTheRegularPay()
    {
        // NC-30 section 12 method (b): 4 allowances take 490.38 + 4 x 96.15 = 875.98 off, so 700 has no tax; (1,000 - 875.98) x 4.09% = 5.07 -> 5, where the flat rate is 12.
        Assert.Equal(5m, BonusAfter("NC", Form(UsStateForm.AllowancesKey, "4"), 700m, 300m));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void VirginiaUsesTheFlatRateWhenItsTaxWasWithheldFromTheRegularPay(bool flatRateAllowed)
    {
        // Virginia tax of 2,229 / 26 = 85.73 on the regular pay allows the flat 500 x 5.75% = 28.75.
        Assert.Equal(28.75m, Bonus("VA", flatRateAllowed));
    }

    [Fact]
    public void VirginiaAddsTheBonusWhenNoVirginiaTaxCameOffTheRegularPay()
    {
        // 300 x 26 = 7,800 is under 8,750 + 930, so no tax; 800 x 26 = 20,800 - 9,680 = 11,120: 120 + 5% x 6,120 = 426 / 26 = 16.38, where the flat rate is 28.75.
        Assert.Equal(16.38m, BonusAfter("VA", Form("personalExemptions", "1"), 300m, 500m));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissouriUsesTheFlatRateWhenItsTaxWasWithheldFromTheRegularPay(bool flatRateAllowed)
    {
        // Form 4282 section 7A: 263 + 4.7% x 26,464 = 1,506.81 / 26 -> 58 of Missouri tax on the regular pay allows the flat 500 x 4.7% = 23.50 -> 24.
        Assert.Equal(24m, Bonus("MO", flatRateAllowed));
    }

    [Fact]
    public void MissouriAddsTheBonusWhenNoMissouriTaxCameOffTheRegularPay()
    {
        // 600 x 26 = 15,600 is under the 16,100 deduction; 1,100 x 26 = 28,600 - 16,100 = 12,500: 263 + 4.7% x 3,064 = 407.01 / 26 -> 16, where the flat rate is 24.
        Assert.Equal(16m, BonusAfter("MO", new UsStateForm(), 600m, 500m));
    }

    [Theory]
    [InlineData(true, "29.50")]
    [InlineData(false, "23.50")]
    public void NewMexicoFollowsTheFederalMethod(bool flatRateAllowed, string expected)
    {
        // FYI-104: flat 500 x 5.9% = 29.50; otherwise 75.56 + 4.7% x 248 = 87.22 less 44.83 + 4.7% x 402 = 63.72, 23.50.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Bonus("NM", flatRateAllowed));
    }

    [Fact]
    public void NewYorkAddsTheBonusWhenNoNewYorkTaxCameOffTheRegularPay()
    {
        // NYS-50-T-NYS method b: 2 allowances take 284.60 + 2 x 38.50 = 361.60, so 350 has no tax; 988.40 on table II-B line 4: 453.40 x .054 = 24.48 + 22.54 = 47.02.
        Assert.Equal(47.02m, BonusAfter("NY", Form(UsStateForm.FilingStatusKey, "single", UsStateForm.AllowancesKey, "2"), 350m, 1000m));
    }

    [Fact]
    public void MississippiAddsTheBonusToTheRegularPay()
    {
        // Pub 89-700 section 9, single (6,000 + 2,300 off): 78,000 - 8,300 - 10,000 = 59,700 x 4% = 2,388 / 26 -> 92, less 33,700 x 4% = 1,348 / 26 -> 52; 40.
        Assert.Equal(40m, BonusAfter("MS", Form(UsStateForm.FilingStatusKey, "S"), 2000m, 1000m));
    }

    [Fact]
    public void MontanaAddsTheBonusToTheRegularPay()
    {
        // Employer Guide, supplemental wages: 86 + 5.65% x 554 = 117.30 -> 117, less 4.7% x 1,381 = 64.91 -> 65; 52.
        Assert.Equal(52m, BonusAfter("MT", new UsStateForm(), 2000m, 1000m));
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void MontanaTakesFivePercentWithNoRegularPayToAddTo(string edition)
    {
        // Employer Guide (2026 and 2027): a flat 5% of the supplemental wage, 1,000 x 5% = 50.
        Assert.Equal(50m, BonusAfter("MT", new UsStateForm(), 0m, 1000m, edition: edition));
    }

    [Fact]
    public void NebraskaAddsTheBonusToTheRegularPay()
    {
        // Circular EN, single with 1 allowance (93.85): 112.40 + 4.6% x 7.15 = 112.73, less 51.65 + 4.48% x 363.15 = 67.92; 44.81.
        Assert.Equal(44.81m, BonusAfter("NE", Form(UsStateForm.FilingStatusKey, "single", UsStateForm.AllowancesKey, "1"), 2000m, 1000m));
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void NebraskaTakesThreeAndAHalfPercentWithNoRegularPayToAddTo(string edition)
    {
        // Circular EN (2026 and 2027): the flat 3.5% rate, 1,000 x 3.5% = 35.00.
        Assert.Equal(35.00m, BonusAfter("NE", Form(UsStateForm.FilingStatusKey, "single", UsStateForm.AllowancesKey, "1"), 0m, 1000m,
            edition: edition));
    }

    [Theory]
    [InlineData(1, 2000, 500, "37.77")]
    [InlineData(2, 3000, 1000, "76.00")]
    public void HawaiiAddsTheBonusToTheRegularPay(int allowances, decimal earlier, decimal bonus, string expected)
    {
        // Booklet A section 14(e), single: 1 allowance, 59,506 -> 3,413.46 / 26 = 131.29 less 46,506 -> 2,431.43 / 26 = 93.52;
        // 2 allowances, 97,362 -> 6,290.51 / 26 = 241.94 less 71,362 -> 4,314.51 / 26 = 165.94.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture),
            BonusAfter("HI", Form(UsStateForm.AllowancesKey, allowances.ToString(CultureInfo.InvariantCulture)), earlier, bonus));
    }

    [Theory]
    [InlineData(2000, 5000, "270.29")]
    [InlineData(500, 1000, "50.62")]
    public void WisconsinAddsTheBonusToTheRegularPay(decimal earlier, decimal bonus, string expected)
    {
        // W-166: 182,000 has no deduction, 1,045.04 + 5.3% x 156,480 = 9,338.48 / 26 = 359.17, less 49,404.40 -> 2,310.91 / 26 = 88.88;
        // 39,000 less 4,155.60 -> 1,539.23 / 26 = 59.20, less 13,000 less 6,702 -> 222.95 / 26 = 8.58.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), BonusAfter("WI", new UsStateForm(), earlier, bonus));
    }

    [Theory]
    [InlineData("2026-07", "22.00")]
    [InlineData("2027-01", "21.00")]
    public void ColoradoAddsTheBonusToThePeriodsWages(string edition, string expected)
    {
        // DR 1098 with the 5,500 allowance: 2026, 85,500 x 4.4% = 3,762 / 26 = 144.69 less 72,500 x 4.4% = 3,190 / 26 = 122.69;
        // 2027, 925 + 4.2% x 60,499 = 3,465.96 / 26 = 133.31 less 925 + 4.2% x 47,499 = 2,919.96 / 26 = 112.31.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), BonusAfter("CO", new UsStateForm(), 3000m, 500m, edition: edition));
    }

    [Fact]
    public void IllinoisAddsTheBonusToTheRegularPay()
    {
        // 100.7050(c) by the federal method, 1 allowance (2,925 / 26 = 112.50): 2,387.50 x 4.95% = 118.18 less 1,887.50 x 4.95% = 93.43; 24.75.
        Assert.Equal(24.75m, BonusAfter("IL", Form(UsStateForm.AllowancesKey, "1"), 2000m, 500m));
    }

    [Theory]
    [InlineData(400, "12.36")]
    [InlineData(1000, "30.90")]
    public void LouisianaAddsTheBonusToTheRegularPay(decimal bonus, string expected)
    {
        // R-1210 formula B (12,875 / 26 = 495.19 off): 2,000 gives 46.50; 2,400 gives 58.86 and 3,000 gives 77.40.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), BonusAfter("LA", Form("deductions", "1"), 2000m, bonus));
    }

    [Fact]
    public void KentuckyAddsTheBonusToTheRegularPay()
    {
        // 103 KAR 18:070 section 3(2): (65,000 - 3,360) x 3.5% = 2,157.40 / 26 = 82.98 less (52,000 - 3,360) x 3.5% = 1,702.40 / 26 = 65.48; 17.50.
        Assert.Equal(17.50m, BonusAfter("KY", new UsStateForm(), 2000m, 500m));
    }
}
