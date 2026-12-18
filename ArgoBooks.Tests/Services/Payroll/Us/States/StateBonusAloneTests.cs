using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.States;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.States;

/// <summary>A 500 bonus on its own check, biweekly, single, blank forms, after 2,000 of regular pay earlier in the period.</summary>
public class StateBonusAloneTests
{
    private static readonly DateTime PayDate = new(2026, 7, 15);

    private static decimal Bonus(string state, bool flatRateAllowed)
    {
        UsStateRates rates = UsTestEditions.Load("2026-07").StateFor(state, PayDate)!;
        IUsStateWithholding withholding = new UsStateWithholdingRegistry().For(state)!;
        return withholding.Withhold(new UsStateWithholdingInput(rates, 0m, 500m, 26, PayDate, new UsStateForm(), new UsW4(), 0m, 0m, 0m, 0m,
            true, state, EarlierRegularWages: 2000m, FlatRateAllowed: flatRateAllowed));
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
    [InlineData(true, 20)]
    [InlineData(false, 20)]
    public void NorthCarolinaUsesTheFlatRateOrTheCombinedPay(bool flatRateAllowed, int expected)
    {
        // NC-30 section 12: flat 500 x 4.09% = 20.45 -> 20; combined (2,500 - 490.38) x 4.09% = 82 less (2,000 - 490.38) x 4.09% = 62, 20.
        Assert.Equal(expected, Bonus("NC", flatRateAllowed));
    }

    [Theory]
    [InlineData(true, "28.75")]
    [InlineData(false, "28.77")]
    public void VirginiaUsesTheFlatRateOnlyWhenRegularWagesWereWithheldFrom(bool flatRateAllowed, string expected)
    {
        // Flat 500 x 5.75% = 28.75; otherwise 65,000 - 8,750: 720 + 5.75% x 39,250 = 2,977 / 26 = 114.50, less 2,229 / 26 = 85.73, 28.77.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Bonus("VA", flatRateAllowed));
    }

    [Theory]
    [InlineData(true, 24)]
    [InlineData(false, 23)]
    public void MissouriUsesTheFlatRateOnlyWhenRegularWagesWereWithheldFrom(bool flatRateAllowed, int expected)
    {
        // Flat 500 x 4.7% = 23.50 -> 24; otherwise 263 + 4.7% x (48,900 - 9,436) = 2,117.81 / 26 -> 81, less 263 + 4.7% x 26,464 = 1,506.81 / 26 -> 58, 23.
        Assert.Equal(expected, Bonus("MO", flatRateAllowed));
    }

    [Theory]
    [InlineData(true, "29.50")]
    [InlineData(false, "23.50")]
    public void NewMexicoFollowsTheFederalMethod(bool flatRateAllowed, string expected)
    {
        // FYI-104: flat 500 x 5.9% = 29.50; otherwise 75.56 + 4.7% x 248 = 87.22 less 44.83 + 4.7% x 402 = 63.72, 23.50.
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Bonus("NM", flatRateAllowed));
    }
}
