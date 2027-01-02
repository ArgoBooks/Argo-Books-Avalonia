using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

// Source: City of Wilmington Earned Income Tax Regulations (July 2020, revised 5/25/2023): 1.25% of wages (s.201), residents on everything, nonresidents on wages earned in the city, cents rounded half up (s.407).
public class DeLocalTaxTests
{
    private const string WilmingtonId = "DE-WILMINGTON";

    private static readonly DeLocalTax Tax = new();

    private static UsPayrollRateTable Rates2026() => UsTestEditions.Load("2026-07");

    private static UsLocalAreaRates Wilmington(UsPayrollRateTable rates) => rates.Area(WilmingtonId)!;

    private static UsLocalTaxInput LocalInput(UsPayrollRateTable rates, bool home, bool work, decimal wages, decimal supplemental = 0m)
    {
        UsLocalAreaRates area = Wilmington(rates);
        return new UsLocalTaxInput(
            rates,
            Employee("DE"),
            home ? [area] : [],
            work ? [area] : [],
            wages,
            supplemental,
            26,
            new DateTime(2026, 7, 15),
            0m,
            wages + supplemental,
            new UsYearToDate(),
            null,
            null);
    }

    private static UsTaxLine Single(IReadOnlyList<UsTaxLine> lines) => Assert.Single(lines);

    #region Resident rules

    [Fact]
    public void AResidentPaysOnePointTwoFiveOfAllWagesWhereverTheyWork()
    {
        // Section 201: 2,000.00 x 1.25% = 25.00.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: true, work: false, 2000m)));

        Assert.Equal(25.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(2000m, line.TaxableWages);
        Assert.Equal("local:DE-WILMINGTON", line.Code);
        Assert.Equal("local:DE-WILMINGTON-FIN", line.AgencyId);
        Assert.Equal("City of Wilmington Department of Finance", line.AgencyName);
    }

    [Fact]
    public void AResidentWhoAlsoWorksInTheCityIsTaxedOnce()
    {
        // 2,000.00 x 1.25% = 25.00, not 50.00.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: true, work: true, 2000m)));

        Assert.Equal(25.00m, line.Employee);
    }

    [Fact]
    public void RegularAndSupplementalWagesAreBothTaxed()
    {
        // (1,500.00 + 500.00) x 1.25% = 25.00.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: true, work: false, 1500m, 500m)));

        Assert.Equal(25.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    #endregion

    #region Nonresident rules

    [Fact]
    public void ANonresidentWorkingInTheCityIsTaxedOnTheirWages()
    {
        // Section 208: fully taxed when hired to work in the city. 1,000.00 x 1.25% = 12.50.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: false, work: true, 1000m)));

        Assert.Equal(12.50m, line.Employee);
    }

    [Fact]
    public void SectionTwoOhNineIllustrationATaxesTheCityShare()
    {
        // Illustration A: 3 of 5 days x 180 = 108 taxable x 1.25% = 1.35.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: false, work: true, 108m)));

        Assert.Equal(1.35m, line.Employee);
    }

    [Fact]
    public void SectionTwoOhNineIllustrationBTaxesTheCityShareOfCommissions()
    {
        // Illustration B: 60,000 / 100,000 x 10,000 = 6,000 x 1.25% = 75.00.
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: false, work: true, 6000m)));

        Assert.Equal(75.00m, line.Employee);
    }

    #endregion

    #region Rounding and nothing to tax

    [Theory]
    [InlineData("1234.56", "15.43")] // 15.432 rounds down.
    [InlineData("1000.40", "12.51")] // 12.505 is half a cent, so it goes up (section 407).
    [InlineData("0.40", "0.01")] // 0.005 goes up to one cent.
    public void CentsRoundHalfUp(string wages, string expected)
    {
        UsTaxLine line = Single(Tax.Calculate(LocalInput(Rates2026(), home: true, work: false, decimal.Parse(wages, System.Globalization.CultureInfo.InvariantCulture))));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), line.Employee);
    }

    [Fact]
    public void NoChosenAreaOrNoWagesMeansNoTax()
    {
        UsPayrollRateTable rates = Rates2026();

        Assert.Empty(Tax.Calculate(LocalInput(rates, home: false, work: false, 2000m)));
        Assert.Empty(Tax.Calculate(LocalInput(rates, home: true, work: false, 0m)));
    }

    #endregion

    #region Engine

    [Fact]
    public void TheEngineChargesWilmingtonThroughTheDelawareClass()
    {
        // Biweekly 2,000.00 pay, no deductions, resident of Wilmington working in Delaware: 2,000.00 x 1.25% = 25.00.
        UsPayrollRateTable source = Rates2026();
        UsPayrollRateTable rates = Edition(State("DE"));
        rates.LocalAreas.Add(Wilmington(source));
        rates.Collectors.AddRange(source.Collectors);
        Employee employee = Employee("DE", us: new UsEmployee { HomeLocalAreaIds = [WilmingtonId] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("DE", 0.03m)), new FakeLocals(new DeLocalTax()));

        UsPayResult result = engine.Calculate(Input(employee, rates, 2000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:DE-WILMINGTON");
        Assert.Equal(25.00m, line.Employee);
        Assert.Equal("local:DE-WILMINGTON-FIN", line.AgencyId);
    }

    #endregion

    #region Edition data

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void TheEditionHoldsWilmingtonAtOnePointTwoFivePercentForResidentsAndNonresidents(string edition)
    {
        UsLocalAreaRates area = Wilmington(UsTestEditions.Load(edition));

        Assert.Equal(0.0125m, area.ResidentRate);
        Assert.Equal(0.0125m, area.NonresidentRate);
        Assert.Equal("DE", area.State);
        Assert.Equal("1.25%", area.RateText);
    }

    [Fact]
    public void ZipAndCensusLookupsFindWilmington()
    {
        // The Census place file (GEOID 1077580) overlaps 19801, 19802, 19803, 19805, 19806, 19807 and 19809 with Wilmington city.
        UsPayrollRateTable rates = Rates2026();

        Assert.Equal(WilmingtonId, Assert.Single(rates.Zips["19801"]));
        Assert.Equal(WilmingtonId, Assert.Single(rates.Zips["19809"]));
        Assert.Equal(WilmingtonId, Assert.Single(rates.Census["place:1077580"]));
        Assert.False(rates.Zips.ContainsKey("19901"));
    }

    [Fact]
    public void TheCollectorFollowsTheQuarterlyAndMonthlyReturnsOfSectionThreeOhThree()
    {
        // Quarterly return due April, July, October and January 15; monthly return due the 15th when over 50 withheld.
        UsCollector collector = Assert.Single(Rates2026().Collectors, c => c.Id == "DE-WILMINGTON-FIN");

        Assert.Equal(2, collector.Deposits.Count);
        UsDepositOption quarterly = Assert.Single(collector.Deposits, d => d.Frequency == UsDepositFrequency.Quarterly);
        Assert.Equal("dayOfMonthAfterQuarter", quarterly.Due.Rule);
        Assert.Equal(15, quarterly.Due.Day);
        UsDepositOption monthly = Assert.Single(collector.Deposits, d => d.Frequency == UsDepositFrequency.Monthly);
        Assert.Equal("dayOfNextMonth", monthly.Due.Rule);
        Assert.Equal(15, monthly.Due.Day);
    }

    #endregion
}
