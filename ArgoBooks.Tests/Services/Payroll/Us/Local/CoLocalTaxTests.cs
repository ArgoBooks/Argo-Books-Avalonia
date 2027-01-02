using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class CoLocalTaxTests
{
    private static readonly UsPayrollRateTable Edition = UsTestEditions.Load("2026-07");
    private static readonly CoLocalTax Tax = new();

    private static UsLocalTaxInput Input(string workArea, decimal wages, int periods, decimal supplemental = 0m, UsYearToDate? ytd = null, bool home = false)
    {
        UsLocalAreaRates area = Edition.Area(workArea)!;
        return new UsLocalTaxInput(Edition, UsEngineTestData.Employee("CO"),
            home ? [area] : [], home ? [] : [area], wages, supplemental, periods, new DateTime(2026, 8, 14),
            0m, wages + supplemental, ytd ?? new UsYearToDate(), null, null);
    }

    private static UsTaxLine Single(UsLocalTaxInput input) => Assert.Single(Tax.Calculate(input));

    [Fact]
    public void TheEditionHoldsTheFourCitiesFiguresFromTheirPages()
    {
        // Denver 5.75 employee and 4.00 employer over 500; Glendale 5 and 5 over 750; Greenwood Village 2 and 2 over 250; Sheridan 3 and 3 with no minimum.
        UsLocalAreaRates denver = Edition.Area("CO-DENVER")!;
        Assert.Equal((5.75m, 500m, "month"), (denver.FlatAmount!.Value, denver.Threshold!.Value, denver.FlatPer));
        Assert.Equal("$5.75 per month", denver.RateText);
        Assert.Equal((5m, 750m), (Edition.Area("CO-GLENDALE")!.FlatAmount!.Value, Edition.Area("CO-GLENDALE")!.Threshold!.Value));
        Assert.Equal((2m, 250m), (Edition.Area("CO-GREENWOODVILLAGE")!.FlatAmount!.Value, Edition.Area("CO-GREENWOODVILLAGE")!.Threshold!.Value));
        Assert.Equal(3m, Edition.Area("CO-SHERIDAN")!.FlatAmount);
        Assert.Null(Edition.Area("CO-SHERIDAN")!.Threshold);
        Assert.Null(Edition.Area("CO-AURORA"));
    }

    [Fact]
    public void DenverBiweeklyTakesTwelveMonthsOverTwentySixPays()
    {
        // 2,000 x 26 = 52,000 a year is over 500 x 12; employee 5.75 x 12 / 26 = 2.6538 -> 2.65, employer 4 x 12 / 26 = 1.8462 -> 1.85.
        UsTaxLine line = Single(Input("CO-DENVER", 2000m, 26));

        Assert.Equal(2.65m, line.Employee);
        Assert.Equal(1.85m, line.Employer);
        Assert.Equal(2000m, line.TaxableWages);
        Assert.Equal("local:CO-DENVER", line.Code);
        Assert.Equal("local:CO-DENVER", line.AgencyId);
        Assert.Equal("Denver Department of Finance, Treasury Division", line.AgencyName);
    }

    [Fact]
    public void DenverMonthlyEarningOf500IsTaxedAndJustUnderIsNot()
    {
        // The page says "at least $500", so exactly 500 pays the full 5.75 and 4.00.
        UsTaxLine line = Single(Input("CO-DENVER", 500m, 12));

        Assert.Equal(5.75m, line.Employee);
        Assert.Equal(4.00m, line.Employer);
        Assert.Empty(Tax.Calculate(Input("CO-DENVER", 499.99m, 12)));
    }

    [Fact]
    public void GlendaleNeedsMoreThan750AMonth()
    {
        // The page says "more than $750", so exactly 750 is not taxed.
        Assert.Empty(Tax.Calculate(Input("CO-GLENDALE", 750m, 12)));
        UsTaxLine line = Single(Input("CO-GLENDALE", 750.01m, 12));
        Assert.Equal(5.00m, line.Employee);
        Assert.Equal(5.00m, line.Employer);
    }

    [Fact]
    public void GreenwoodVillageWeeklyTakesTheWeeksShareOfTwoDollarsAMonth()
    {
        // 100 x 52 = 5,200 is over 250 x 12 = 3,000; 2 x 12 / 52 = 0.4615 -> 0.46 each. 57 x 52 = 2,964 is under 3,000.
        UsTaxLine line = Single(Input("CO-GREENWOODVILLAGE", 100m, 52));

        Assert.Equal(0.46m, line.Employee);
        Assert.Equal(0.46m, line.Employer);
        Assert.Empty(Tax.Calculate(Input("CO-GREENWOODVILLAGE", 57m, 52)));
    }

    [Fact]
    public void SheridanHasNoMinimumButNeedsPay()
    {
        // 3 x 12 / 24 = 1.50 each, on any pay above zero.
        UsTaxLine line = Single(Input("CO-SHERIDAN", 1m, 24));

        Assert.Equal(1.50m, line.Employee);
        Assert.Equal(1.50m, line.Employer);
        Assert.Empty(Tax.Calculate(Input("CO-SHERIDAN", 0m, 24)));
    }

    [Fact]
    public void ABonusCountsTowardTheMonthlyThreshold()
    {
        // 400 regular + 100 bonus is 500 a month in Denver.
        Assert.Equal(5.75m, Single(Input("CO-DENVER", 400m, 12, supplemental: 100m)).Employee);
    }

    [Fact]
    public void TheYearNeverTakesMoreThanTwelveMonths()
    {
        // Weekly Denver: 69 / 52 = 1.33 a pay, but with 68.00 already withheld only 69 - 68 = 1.00 is left; employer 48 - 47.50 = 0.50.
        var ytd = new UsYearToDate
        {
            Employee = new Dictionary<string, decimal> { ["local:CO-DENVER"] = 68m },
            Employer = new Dictionary<string, decimal> { ["local:CO-DENVER"] = 47.50m },
        };
        UsTaxLine line = Single(Input("CO-DENVER", 800m, 52, ytd: ytd));

        Assert.Equal(1.00m, line.Employee);
        Assert.Equal(0.50m, line.Employer);
        Assert.Empty(Tax.Calculate(Input("CO-DENVER", 800m, 52, ytd: new UsYearToDate
        {
            Employee = new Dictionary<string, decimal> { ["local:CO-DENVER"] = 69m },
            Employer = new Dictionary<string, decimal> { ["local:CO-DENVER"] = 48m },
        })));
    }

    [Fact]
    public void OnlyTheWorkCityIsChargedNotTheHomeCity()
    {
        Assert.Empty(Tax.Calculate(Input("CO-DENVER", 2000m, 26, home: true)));
        Assert.Empty(Tax.Calculate(Input("CO-DENVER", 2000m, 26) with { WorkAreas = [] }));
    }

    [Fact]
    public void ZipAndCensusLookupsFindTheCity()
    {
        // 80202 is downtown Denver and 80111 is Greenwood Village; the Census place GEOIDs are Denver 0820000 and Greenwood Village 0833035.
        Assert.Contains("CO-DENVER", Edition.Zips["80202"]);
        Assert.Contains("CO-GREENWOODVILLAGE", Edition.Zips["80111"]);
        Assert.Equal(["CO-DENVER"], Edition.Census["place:0820000"]);
        Assert.Equal(["CO-GREENWOODVILLAGE"], Edition.Census["place:0833035"]);
        Assert.Equal("CO-DENVER", Assert.Single(Edition.Collectors, c => c.Id == "CO-DENVER").Id);
        Assert.Equal(2, Edition.Collectors.Single(c => c.Id == "CO-DENVER").Deposits.Count);
    }

    [Fact]
    public void ThePayRunEngineChargesTheDenverTaxBesideStateTax()
    {
        // 2,000 biweekly: Colorado's fake 4% = 80.00; Denver OPT 2.65 from the employee and 1.85 from the employer.
        UsPayrollRateTable table = UsEngineTestData.Edition(UsEngineTestData.State("CO"));
        table.Collectors.AddRange(Edition.Collectors);
        table.LocalAreas.AddRange(Edition.LocalAreas);
        Employee employee = UsEngineTestData.Employee("CO", us: new UsEmployee { WorkLocalAreaIds = ["CO-DENVER"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("CO", 0.04m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, table, 2000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:CO-DENVER");
        Assert.Equal(2.65m, line.Employee);
        Assert.Equal(1.85m, line.Employer);
        Assert.Equal("local:CO-DENVER", line.AgencyId);
        Assert.Equal(80.00m, Assert.Single(result.Taxes, t => t.Code == "state:CO").Employee);
    }
}
