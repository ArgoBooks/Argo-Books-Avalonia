using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The AW ceiling's estimate at each AW payment and its recompute, against CPF Board's "Examples for computation of Additional Wage (AW) Ceiling".</summary>
public class SgAwCeilingTests
{
    private static readonly SgCpfRates Rates = SgCpfTestRates.For(2026);

    private static readonly SgCpfRate Below55 = Rate(0);

    private static readonly SgCpfRate Above55 = Rate(55);

    private static SgCpfRate Rate(int ageAbove)
    {
        SgCpfBand band = Rates.Tables.Single(t => t.Id == "1").Bands.Single(b => b.AgeAbove == ageAbove);
        return new SgCpfRate("1", band.Label, band.Employer, band.Employee, band.PhaseIn);
    }

    private static SgCpfMonth Paid(int month, decimal ow, decimal aw, decimal awSubject, decimal total, decimal employee, SgCpfRate? rate = null) =>
        new(new DateTime(2026, month, 1), ow, aw, awSubject, total, employee, rate ?? Below55);

    [Theory]
    [InlineData("0", "9000", 12, "0", "6000")]
    [InlineData("40000", "9000", 7, "6000", "0")]
    [InlineData("0", "4500", 12, "0", "48000")]
    [InlineData("9000", "4500", 10, "5000", "43000")]
    [InlineData("49500", "4500", 1, "45000", "3000")]
    [InlineData("8000", "10000", 11, "2850.60", "3149.40")]
    [InlineData("16000", "10000", 10, "6000", "0")]
    [InlineData("0", "500", 12, "0", "96000")]
    [InlineData("3000", "500", 6, "95900", "100")]
    [InlineData("0", "10000", 7, "0", "46000")]
    [InlineData("21500", "8000", 8, "10000", "6500")]
    public void TheEstimatesInCpfsExamples(string owSubjectEarlier, string owThisMonth, int monthsLeft, string awSubjectEarlier, string left)
    {
        decimal estimate = SgAwCeiling.Estimate(Rates, D(owSubjectEarlier), D(owThisMonth), monthsLeft, D(awSubjectEarlier));

        Assert.Equal(D(left), estimate);
    }

    [Fact]
    public void FarahsDecemberLeaves6000ForHerAws()
    {
        Assert.Equal(6_000m, SgAwCeiling.Estimate(Rates, 8_000m * 11, 8_000m, 1, 0m));
    }

    [Fact]
    public void Example9TheJuneRecomputeAfterLeaving()
    {
        SgCpfMonth[] months =
        [
            Paid(1, 10_000m, 2_850.60m, 2_850.60m, 4_015m, 2_170m),
            Paid(2, 10_000m, 3_753.82m, 3_149.40m, 4_125m, 2_229m),
            Paid(3, 10_000m, 25_000m, 0m, 2_960m, 1_600m),
            Paid(4, 10_000m, 6_022.94m, 0m, 2_960m, 1_600m),
            Paid(5, 10_000m, 0m, 0m, 2_960m, 1_600m),
            Paid(6, 10_000m, 0m, 0m, 2_960m, 1_600m),
        ];

        SgAwRecompute recompute = SgAwCeiling.Recompute(Rates, months);

        Assert.Equal([new DateTime(2026, 2, 1), new DateTime(2026, 3, 1), new DateTime(2026, 4, 1)], recompute.TopUps.Select(t => t.Month));
        Assert.Equal([224m, 9_250m, 2_228m], recompute.TopUps.Select(t => t.Total));
        Assert.Equal(11_702m, recompute.TopUps.Sum(t => t.Total));
        Assert.Equal(6_325m, recompute.TopUps.Sum(t => t.Employee));
        Assert.Equal(5_377m, recompute.TopUps.Sum(t => t.Total - t.Employee));
        Assert.Equal(0m, recompute.Excess);
    }

    [Fact]
    public void Example9MonthByMonth()
    {
        var months = new List<SgCpfMonth>();
        decimal[] aw = [2_850.60m, 3_753.82m, 25_000m, 6_022.94m, 0m, 0m];
        (decimal Total, decimal Employee)[] expected = [(4_015m, 2_170m), (4_125m, 2_229m), (2_960m, 1_600m), (2_960m, 1_600m), (2_960m, 1_600m), (2_960m, 1_600m)];
        for (int month = 1; month <= 6; month++)
        {
            decimal owEarlier = months.Sum(m => Math.Min(m.Ow, Rates.OwCeiling));
            decimal awEarlier = months.Sum(m => m.AwSubject);
            // June is his last month, so the estimate counts no months after it.
            int monthsLeft = month == 6 ? 1 : 13 - month;
            decimal left = SgAwCeiling.Estimate(Rates, owEarlier, 8_000m, monthsLeft, awEarlier);
            SgCpfAmount cpf = SgCpf.Contribution(Rates, Below55, 10_000m, aw[month - 1], left);
            Assert.Equal(expected[month - 1], (cpf.Total, cpf.Employee));
            months.Add(new SgCpfMonth(new DateTime(2026, month, 1), 10_000m, aw[month - 1], cpf.AwSubject, cpf.Total, cpf.Employee, Below55));
        }

        SgAwRecompute june = SgAwCeiling.Recompute(Rates, months);
        Assert.Equal((11_702m, 6_325m), (june.TopUps.Sum(t => t.Total), june.TopUps.Sum(t => t.Employee)));

        decimal julyLeft = SgAwCeiling.Estimate(Rates, 48_000m, 0m, 1, months.Sum(m => m.Aw));
        SgCpfAmount july = SgCpf.Contribution(Rates, Below55, 0m, 62_372.64m, julyLeft);
        Assert.Equal(16_372.64m, july.AwSubject);
        Assert.Equal((6_058m, 3_274m, 2_784m), (july.Total, july.Employee, july.Employer));
    }

    [Fact]
    public void Example14TheShortfallUsesTheRateOfTheMonthEachAwWasPaidIn()
    {
        SgCpfMonth[] months =
        [
            Paid(1, 10_000m, 2_850.60m, 2_850.60m, 4_015m, 2_170m),
            Paid(2, 10_000m, 3_100.40m, 3_100.40m, 4_107m, 2_220m),
            Paid(3, 10_000m, 24_000.50m, 49m, 2_978m, 1_609m),
            Paid(4, 10_000m, 7_022.50m, 0m, 2_720m, 1_440m, Above55),
            Paid(5, 10_000m, 0m, 0m, 2_720m, 1_440m, Above55),
            Paid(6, 10_000m, 0m, 0m, 2_720m, 1_440m, Above55),
        ];

        SgAwRecompute recompute = SgAwCeiling.Recompute(Rates, months);

        Assert.Equal(11_250m, recompute.TopUps.Sum(t => t.Total));
        Assert.Equal([4_790m, 1_264m], recompute.TopUps.Select(t => t.Employee));
        Assert.Equal(5_196m, recompute.TopUps.Sum(t => t.Total - t.Employee));
        Assert.Equal(0m, recompute.Excess);

        decimal julyLeft = SgAwCeiling.Estimate(Rates, 48_000m, 0m, 1, months.Sum(m => m.Aw));
        SgCpfAmount july = SgCpf.Contribution(Rates, Above55, 0m, 63_026m, julyLeft);
        Assert.Equal(17_026m, july.AwSubject);
        Assert.Equal((5_789m, 3_064m, 2_725m), (july.Total, july.Employee, july.Employer));
    }

    [Fact]
    public void Example11AnAwPaymentAfterAPayCutTopsUpTheEarlierAwFirst()
    {
        SgCpfMonth[] months =
        [
            Paid(1, 10_000m, 0m, 0m, 2_960m, 1_600m),
            Paid(2, 10_000m, 20_000m, 6_000m, 5_180m, 2_800m),
            Paid(3, 10_000m, 0m, 0m, 2_960m, 1_600m),
            Paid(4, 10_000m, 20_000m, 0m, 2_960m, 1_600m),
            Paid(5, 10_000m, 0m, 0m, 2_960m, 1_600m),
            Paid(6, 10_000m, 20_000m, 0m, 2_960m, 1_600m),
            Paid(7, 5_000m, 0m, 0m, 1_700m, 900m, Above55),
            Paid(8, 5_000m, 20_000m, 0m, 1_700m, 900m, Above55),
        ];
        decimal ceiling = SgAwCeiling.Estimate(Rates, 8_000m * 6 + 5_000m, 5_000m, 5, 0m);

        SgAwRecompute august = SgAwCeiling.Recompute(Rates, months, ceiling);

        Assert.Equal(24_000m, ceiling);
        Assert.Equal([new DateTime(2026, 2, 1), new DateTime(2026, 4, 1)], august.TopUps.Select(t => t.Month));
        Assert.Equal(6_660m, august.TopUps.Sum(t => t.Total));
        Assert.Equal(3_600m, august.TopUps.Sum(t => t.Employee));
        Assert.Equal(0m, august.Excess);
        Assert.Equal(0m, SgAwCeiling.Estimate(Rates, 8_000m * 6 + 5_000m, 5_000m, 5, months[..7].Sum(m => m.Aw)));
    }

    [Fact]
    public void Example11DecemberHasNothingLeftToDoOnceAugustToppedUp()
    {
        var months = new List<SgCpfMonth>
        {
            Paid(2, 10_000m, 20_000m, 20_000m, 10_360m, 5_600m),
            Paid(4, 10_000m, 20_000m, 4_000m, 4_440m, 2_400m),
            Paid(6, 10_000m, 20_000m, 0m, 2_960m, 1_600m),
            Paid(8, 5_000m, 20_000m, 0m, 1_700m, 900m, Above55),
            Paid(10, 5_000m, 20_000m, 0m, 1_700m, 900m, Above55),
        };
        foreach (int month in new[] { 1, 3, 5 })
        {
            months.Add(Paid(month, 10_000m, 0m, 0m, 2_960m, 1_600m));
        }

        foreach (int month in new[] { 7, 9, 11, 12 })
        {
            months.Add(Paid(month, 5_000m, 0m, 0m, 1_700m, 900m, Above55));
        }

        SgAwRecompute december = SgAwCeiling.Recompute(Rates, months);

        Assert.Empty(december.TopUps);
        Assert.Equal(0m, december.Excess);
    }

    [Fact]
    public void Example1HasNothingToRecomputeInDecember()
    {
        var months = new List<SgCpfMonth> { Paid(1, 9_000m, 12_000m, 6_000m, 5_180m, 2_800m) };
        for (int month = 2; month <= 12; month++)
        {
            decimal aw = month switch { 6 => 10_000m, 12 => 78_000m, _ => 0m };
            months.Add(Paid(month, 9_000m, aw, 0m, 2_960m, 1_600m));
        }

        SgAwRecompute december = SgAwCeiling.Recompute(Rates, months);

        Assert.Empty(december.TopUps);
        Assert.Equal(0m, december.Excess);
    }

    [Fact]
    public void ARaiseAfterABonusLeavesTooMuchCpfPaidOnIt()
    {
        // Derived from CPF's Example 3: 4,500 a month to March, then 8,000, puts the ceiling at 16,500, below the 40,000 that got CPF in March.
        var months = new List<SgCpfMonth>();
        for (int month = 1; month <= 12; month++)
        {
            decimal ow = month <= 3 ? 4_500m : 8_000m;
            months.Add(month == 3
                ? Paid(month, ow, 40_000m, 40_000m, 16_465m, 8_900m)
                : Paid(month, ow, 0m, 0m, ow * 0.37m, ow * 0.2m));
        }

        SgAwRecompute december = SgAwCeiling.Recompute(Rates, months);

        Assert.Empty(december.TopUps);
        Assert.Equal(8_695m, december.Excess);
    }

    private static decimal D(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
}
