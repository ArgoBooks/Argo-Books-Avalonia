using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

public class IndiaEsiTests
{
    private static readonly IndiaEsiRates Rates = IndiaRateTestData.Esi();

    private static PayRunLine Covered(DateTime wageMonth) => new() { India = new IndiaPayLine { WageMonth = wageMonth, EsiCovered = true } };

    [Theory]
    [InlineData(15_500, 31, 117, 504)]
    [InlineData(12_400, 31, 93, 403)]
    [InlineData(17_032, 30, 128, 554)]
    [InlineData(11_500, 31, 87, 374)]
    public void BothSharesAreRoundedUpToTheNextRupee(int wages, int daysPaid, int employee, int employer)
    {
        Assert.Equal(((decimal)employee, (decimal)employer), IndiaEsi.Contributions(wages, daysPaid, Rates));
    }

    [Theory]
    [InlineData(5_280, 30, 0, 172)]
    [InlineData(5_310, 30, 40, 173)]
    public void AtTheLowDailyWageTheEmployeePaysNothingAndTheEmployerStillPays(int wages, int daysPaid, int employee, int employer)
    {
        Assert.Equal(((decimal)employee, (decimal)employer), IndiaEsi.Contributions(wages, daysPaid, Rates));
    }

    [Theory]
    [InlineData(21_000, false, true)]
    [InlineData(21_001, false, false)]
    [InlineData(25_000, true, true)]
    [InlineData(25_001, true, false)]
    public void WagesWithinTheCeilingAreCovered(int wages, bool disability, bool covered)
    {
        Assert.Equal(covered, IndiaEsi.IsCovered(new IndiaEmployee { HasDisability = disability }, wages, new DateTime(2026, 12, 1), [], Rates));
    }

    [Fact]
    public void CoverEarlierInTheContributionPeriodLastsToItsEnd()
    {
        PayRunLine october = Covered(new DateTime(2026, 10, 1));

        Assert.True(IndiaEsi.IsCovered(new IndiaEmployee(), 23_000m, new DateTime(2027, 3, 1), [october], Rates));
        Assert.False(IndiaEsi.IsCovered(new IndiaEmployee(), 23_000m, new DateTime(2027, 4, 1), [october], Rates));
    }

    [Fact]
    public void CoverFromTheEarlierPeriodDoesNotCarryOver()
    {
        PayRunLine september = Covered(new DateTime(2026, 9, 1));

        Assert.False(IndiaEsi.IsCovered(new IndiaEmployee(), 23_000m, new DateTime(2026, 10, 1), [september], Rates));
    }

    [Theory]
    [InlineData(15_500, true)]
    [InlineData(23_000, false)]
    public void WagesWithinTheCeilingWhenThePeriodStartsKeepCover(int wagesAtPeriodStart, bool covered)
    {
        Assert.Equal(covered, IndiaEsi.IsCovered(new IndiaEmployee(), 23_000m, new DateTime(2026, 10, 1), [], Rates, wagesAtPeriodStart));
    }

    [Fact]
    public void EsiPaidBeforeArgoBooksInThePeriodKeepsCover()
    {
        var employee = new IndiaEmployee
        {
            TaxYears =
            [
                new IndiaTaxYearDetails
                {
                    TaxYear = "2026-27",
                    PaidBeforeArgo =
                    [
                        new IndiaEarlierMonth { Month = new DateTime(2026, 9, 30), Gross = 19_500m, Esi = 117m },
                        new IndiaEarlierMonth { Month = new DateTime(2026, 10, 31), Gross = 19_500m, Esi = 117m },
                    ],
                },
            ],
        };
        var withoutEsi = new IndiaEmployee
        {
            TaxYears = [new IndiaTaxYearDetails { TaxYear = "2026-27", PaidBeforeArgo = [new IndiaEarlierMonth { Month = new DateTime(2026, 10, 31), Gross = 23_000m }] }],
        };

        Assert.True(IndiaEsi.IsCovered(employee, 23_000m, new DateTime(2026, 12, 1), [], Rates));
        Assert.False(IndiaEsi.IsCovered(employee, 23_000m, new DateTime(2027, 4, 1), [], Rates));
        Assert.False(IndiaEsi.IsCovered(withoutEsi, 23_000m, new DateTime(2026, 12, 1), [], Rates));
    }

    [Theory]
    [InlineData("2026-12-01", "2027-03-31")]
    [InlineData("2026-10-01", "2027-03-31")]
    [InlineData("2026-04-01", "2026-09-30")]
    [InlineData("2026-09-01", "2026-09-30")]
    [InlineData("2027-02-01", "2027-03-31")]
    public void CoverRunsToTheEndOfTheContributionPeriod(string month, string until)
    {
        DateTime Parse(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(Parse(until), IndiaEsi.CoveredUntil(Parse(month), Rates));
    }
}
