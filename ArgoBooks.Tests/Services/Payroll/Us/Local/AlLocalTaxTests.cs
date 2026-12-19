using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class AlLocalTaxTests
{
    private static readonly UsPayrollRateTable Edition = UsTestEditions.Load("2026-07");
    private static readonly AlLocalTax Tax = new();

    private static UsLocalTaxInput Input(string[] workAreas, decimal wages, int periods = 26, decimal supplemental = 0m, string[]? homeAreas = null) =>
        new(Edition, UsEngineTestData.Employee("AL"),
            (homeAreas ?? []).Select(id => Edition.Area(id)!).ToList(), workAreas.Select(id => Edition.Area(id)!).ToList(),
            wages, supplemental, periods, new DateTime(2026, 8, 14), 0m, wages + supplemental, new UsYearToDate(), null, null);

    private static UsTaxLine Single(UsLocalTaxInput input) => Assert.Single(Tax.Calculate(input));

    [Fact]
    public void TheEditionHoldsTheSixCitiesRatesFromTheirOwnCodes()
    {
        // Birmingham 3A-2-2 one percent; Gadsden 74-112 two percent; Opelika 14-27 one per centum; Auburn 12-34 one percent; Leeds page 1%; Midfield ordinance 2008-6 one per centum.
        Assert.Equal(0.01m, Edition.Area("AL-BIRMINGHAM")!.ResidentRate);
        Assert.Equal(0.02m, Edition.Area("AL-GADSDEN")!.ResidentRate);
        Assert.Equal(0.01m, Edition.Area("AL-OPELIKA")!.ResidentRate);
        Assert.Equal(0.01m, Edition.Area("AL-AUBURN")!.ResidentRate);
        Assert.Equal(0.01m, Edition.Area("AL-LEEDS")!.ResidentRate);
        Assert.Equal(0.01m, Edition.Area("AL-MIDFIELD")!.ResidentRate);
        Assert.Equal("2%", Edition.Area("AL-GADSDEN")!.RateText);
        Assert.Equal("1%", Edition.Area("AL-OPELIKA")!.RateText);
        Assert.Null(Edition.Area("AL-TUSKEGEE"));
    }

    [Fact]
    public void LeedsGuideExampleOfThreeThousandAMonthWithholdsThirty()
    {
        // The Leeds employer's guide: $3,000 in a month x 1% = $30.
        UsTaxLine line = Single(Input(["AL-LEEDS"], 3000m, 12));

        Assert.Equal(30.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(3000m, line.TaxableWages);
        Assert.Equal("local:AL-LEEDS", line.Code);
        Assert.Equal("local:AL-LEEDS", line.AgencyId);
        Assert.Equal("City of Leeds", line.AgencyName);
    }

    [Fact]
    public void BirminghamTakesOnePercentOfTheWholePay()
    {
        // 1,234.56 x 1% = 12.3456 -> 12.35.
        Assert.Equal(12.35m, Single(Input(["AL-BIRMINGHAM"], 1234.56m)).Employee);
        Assert.Equal(20.00m, Single(Input(["AL-BIRMINGHAM"], 2000m)).Employee);
    }

    [Fact]
    public void GadsdenTakesTwoPercent()
    {
        // 1,234.56 x 2% = 24.6912 -> 24.69.
        Assert.Equal(24.69m, Single(Input(["AL-GADSDEN"], 1234.56m)).Employee);
    }

    [Fact]
    public void MidfieldRoundsAHalfCentUp()
    {
        // 500.50 x 1% = 5.005 -> 5.01.
        Assert.Equal(5.01m, Single(Input(["AL-MIDFIELD"], 500.50m)).Employee);
    }

    [Fact]
    public void ABonusIsTaxedLikeRegularPay()
    {
        // Auburn 2,500 + 500 bonus = 3,000 x 1% = 30.00.
        UsTaxLine line = Single(Input(["AL-AUBURN"], 2500m, supplemental: 500m));

        Assert.Equal(30.00m, line.Employee);
        Assert.Equal(3000m, line.TaxableWages);
    }

    [Fact]
    public void ResidentsOfTheCityWhoWorkElsewhereAreNotCharged()
    {
        // The fee is for working in the city, so a home area alone charges nothing.
        Assert.Empty(Tax.Calculate(Input([], 2000m, homeAreas: ["AL-BIRMINGHAM"])));
        Assert.Empty(Tax.Calculate(Input(["AL-BIRMINGHAM"], 0m)));
    }

    [Fact]
    public void EachChosenWorkCityGetsItsOwnLine()
    {
        // 1,000 in Opelika at 1% = 10.00 and in Gadsden at 2% = 20.00.
        IReadOnlyList<UsTaxLine> lines = Tax.Calculate(Input(["AL-OPELIKA", "AL-GADSDEN"], 1000m));

        Assert.Equal([10.00m, 20.00m], lines.Select(l => l.Employee));
    }

    [Fact]
    public void CollectorsHoldTheirDepositRulesFromTheCodes()
    {
        // Birmingham, Gadsden, Leeds and Midfield pay monthly by the 20th; Opelika and Auburn pay quarterly by the last day of the month after.
        foreach (string id in new[] { "AL-BIRMINGHAM", "AL-GADSDEN", "AL-LEEDS", "AL-MIDFIELD" })
        {
            UsDepositOption monthly = Assert.Single(Edition.Collectors.Single(c => c.Id == id).Deposits);
            Assert.Equal(UsDepositFrequency.Monthly, monthly.Frequency);
            Assert.Equal(("dayOfNextMonth", 20), (monthly.Due.Rule, monthly.Due.Day));
        }

        foreach (string id in new[] { "AL-OPELIKA", "AL-AUBURN" })
        {
            UsDepositOption quarterly = Assert.Single(Edition.Collectors.Single(c => c.Id == id).Deposits);
            Assert.Equal(UsDepositFrequency.Quarterly, quarterly.Frequency);
            Assert.Equal("lastDayOfMonthAfterQuarter", quarterly.Due.Rule);
        }
    }

    [Fact]
    public void ZipAndCensusLookupsFindTheCity()
    {
        // 35203 is downtown Birmingham, 36801 is Opelika and 35901 is Gadsden; the Census place GEOIDs are Birmingham 0107000, Opelika 0157048 and Gadsden 0128696.
        Assert.Contains("AL-BIRMINGHAM", Edition.Zips["35203"]);
        Assert.Contains("AL-OPELIKA", Edition.Zips["36801"]);
        Assert.Contains("AL-GADSDEN", Edition.Zips["35901"]);
        Assert.Equal(["AL-BIRMINGHAM"], Edition.Census["place:0107000"]);
        Assert.Equal(["AL-OPELIKA"], Edition.Census["place:0157048"]);
        Assert.Equal(["AL-GADSDEN"], Edition.Census["place:0128696"]);
    }

    [Fact]
    public void TheSecondEditionHasTheSameCities()
    {
        UsPayrollRateTable next = UsTestEditions.Load("2027-01");

        Assert.Equal(0.02m, next.Area("AL-GADSDEN")!.ResidentRate);
        Assert.Equal(0.01m, next.Area("AL-OPELIKA")!.ResidentRate);
    }

    [Fact]
    public void ThePayRunEngineChargesTheBirminghamFeeBesideStateTax()
    {
        // 2,000 biweekly: Alabama's fake 4% = 80.00; Birmingham 2,000 x 1% = 20.00.
        UsPayrollRateTable table = UsEngineTestData.Edition(UsEngineTestData.State("AL"));
        table.Collectors.AddRange(Edition.Collectors);
        table.LocalAreas.AddRange(Edition.LocalAreas);
        Employee employee = UsEngineTestData.Employee("AL", us: new UsEmployee { WorkLocalAreaIds = ["AL-BIRMINGHAM"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("AL", 0.04m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, table, 2000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:AL-BIRMINGHAM");
        Assert.Equal(20.00m, line.Employee);
        Assert.Equal("local:AL-BIRMINGHAM", line.AgencyId);
        Assert.Equal(80.00m, Assert.Single(result.Taxes, t => t.Code == "state:AL").Employee);
    }
}
