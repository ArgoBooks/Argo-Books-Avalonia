using System.Text.Json;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class InLocalTaxTests
{
    private static readonly InLocalTax Tax = new();

    // Departmental Notice #1 R47 (effective Oct. 1, 2026) gives the state rate 2.95% and each county's rate.
    private static UsLocalAreaRates Area(string code, string name, decimal rate, decimal stateRate = 0.0295m) => new()
    {
        Id = $"IN-{code}",
        State = "IN",
        Name = $"{name} County",
        Kind = "county",
        Family = "in-county",
        ResidentRate = rate,
        NonresidentRate = rate,
        CollectorId = "IN-DOR",
        Parameters = JsonDocument.Parse($"{{\"stateRate\":{stateRate}}}").RootElement.Clone(),
    };

    private static readonly UsLocalAreaRates Marion = Area("49", "Marion", 0.0202m);
    private static readonly UsLocalAreaRates Allen = Area("02", "Allen", 0.0159m);
    private static readonly UsLocalAreaRates Whitley = Area("92", "Whitley", 0.016829m);
    private static readonly UsLocalAreaRates Boone = Area("06", "Boone", 0.0171m);

    private static UsPayrollRateTable Rates(params UsLocalAreaRates[] areas)
    {
        UsPayrollRateTable table = Edition(State("IN"));
        table.LocalAreas.AddRange(areas);
        table.Collectors.Add(new UsCollector { Id = "IN-DOR", Name = "Indiana Department of Revenue" });
        return table;
    }

    private static IReadOnlyList<UsTaxLine> Calculate(UsLocalAreaRates[] home, UsLocalAreaRates[] work, decimal stateWages, decimal stateTax) =>
        Tax.Calculate(new UsLocalTaxInput(Rates(home.Concat(work).Distinct().ToArray()), Employee("IN"), home, work, stateWages, 0m, 26,
            PayDate, stateTax, stateWages, new UsYearToDate(), null, null));

    [Fact]
    public void ItIsBuiltForIndianaAndAsksTheEmployeeNothing()
    {
        Assert.Equal("IN", Tax.State);
        Assert.True(Tax.IsImplemented);
        Assert.Empty(Tax.FormFields);
    }

    [Fact]
    public void TheHomeCountyChargesItsRateOnTheIncomeTheStateTaxCameFrom()
    {
        // State tax 29.50 is 1,000 x 2.95%; Marion's 2.02% on 1,000 = 20.20.
        UsTaxLine line = Assert.Single(Calculate([Marion], [], 1000m, 29.50m));

        Assert.Equal("local:IN-49", line.Code);
        Assert.Equal("Marion County income tax", line.Name);
        Assert.Equal("local:IN-DOR", line.AgencyId);
        Assert.Equal("Indiana Department of Revenue", line.AgencyName);
        Assert.Equal(20.20m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(1000m, line.TaxableWages);
    }

    [Fact]
    public void SomeoneLivingOutsideIndianaPaysTheCountyTheyWorkIn()
    {
        // Allen 1.59% on 1,000 = 15.90.
        UsTaxLine line = Assert.Single(Calculate([], [Allen], 1000m, 29.50m));

        Assert.Equal("local:IN-02", line.Code);
        Assert.Equal(15.90m, line.Employee);
    }

    [Fact]
    public void TheHomeCountyWinsOverTheWorkCounty()
    {
        UsTaxLine line = Assert.Single(Calculate([Marion], [Allen], 1000m, 29.50m));

        Assert.Equal("local:IN-49", line.Code);
        Assert.Equal(20.20m, line.Employee);
    }

    [Fact]
    public void RatesWithSixDecimalsAreKept()
    {
        // Whitley 1.6829% on 1,000 = 16.829, rounded to 16.83.
        Assert.Equal(16.83m, Assert.Single(Calculate([Whitley], [], 1000m, 29.50m)).Employee);

        // Boone 1.71% on 1,000 = 17.10.
        Assert.Equal(17.10m, Assert.Single(Calculate([Boone], [], 1000m, 29.50m)).Employee);
    }

    [Fact]
    public void TheNoticesExampleGivesFourDollarsSeventyThree()
    {
        // The notice's weekly 800 salary with 473.08 taxable pays 13.96 state tax and 0.01 x 473.08 = 4.73 county tax.
        var county = Area("00", "Example", 0.01m);
        UsTaxLine line = Assert.Single(Calculate([county], [], 473.08m, 13.96m));

        Assert.Equal(4.73m, line.Employee);
    }

    [Fact]
    public void TheBaseNeverExceedsTheStatesTaxableWages()
    {
        // 100 of state wages cannot carry 5.00 of state tax at 2.95%, so the county's base stays 100: 2.02.
        UsTaxLine line = Assert.Single(Calculate([Marion], [], 100m, 5.00m));

        Assert.Equal(2.02m, line.Employee);
        Assert.Equal(100m, line.TaxableWages);
    }

    [Fact]
    public void NothingIsChargedWithoutStateTaxOrACounty()
    {
        Assert.Empty(Calculate([Marion], [], 1000m, 0m));
        Assert.Empty(Calculate([], [], 1000m, 29.50m));
    }

    [Fact]
    public void ThroughTheEngineTheCountyFollowsTheStateTax()
    {
        // 2,000 at 2.95% is 59.00 state tax, so the base is 2,000 and Marion's 2.02% is 40.40.
        Employee employee = Employee("IN", us: new UsEmployee { HomeLocalAreaIds = ["IN-49"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("IN", 0.0295m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, Rates(Marion), 2000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:IN-49");
        Assert.Equal(40.40m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
        Assert.Equal("local:IN-DOR", line.AgencyId);
    }

    private static readonly UsPayrollRateTable Real = UsTestEditions.Load("2026-07");
    private static readonly UsPayrollRateTable Next = UsTestEditions.Load("2027-01");

    [Fact]
    public void TheEditionsAreasCarryTheNoticesRates()
    {
        // R47: Adams 0.016, Marion 0.0202, Whitley 0.016829, Boone 0.0171, Miami 0.0254, Monroe 0.0214, Tippecanoe 0.0128, LaPorte 0.0145.
        Assert.Equal(0.016m, Real.Area("IN-01")!.ResidentRate);
        Assert.Equal(0.0202m, Real.Area("IN-49")!.ResidentRate);
        Assert.Equal(0.016829m, Real.Area("IN-92")!.ResidentRate);
        Assert.Equal(0.0171m, Real.Area("IN-06")!.ResidentRate);
        Assert.Equal(0.0254m, Real.Area("IN-52")!.ResidentRate);
        Assert.Equal(0.0128m, Real.Area("IN-79")!.ResidentRate);
        Assert.Equal(0.0295m, Real.Area("IN-49")!.Parameters.GetProperty("stateRate").GetDecimal());

        List<UsLocalAreaRates> indiana = Real.LocalAreas.Where(a => a.State == "IN").ToList();
        Assert.Equal(92, indiana.Count);
        Assert.All(indiana, a => Assert.Contains(Real.Collectors, c => c.Id == a.CollectorId));
        Assert.All(indiana, a => Assert.True(a.ResidentRate > 0m && a.ResidentRate == a.NonresidentRate));
    }

    [Fact]
    public void The2027EditionCarriesTheJanuary2027Notice()
    {
        // R48 (Jan. 1, 2027): Miami 0.024, Monroe 0.02205, Tippecanoe 0.0138, LaPorte 0.0165, Boone 0.0171; state rate 2.90%.
        Assert.Equal(0.024m, Next.Area("IN-52")!.ResidentRate);
        Assert.Equal(0.02205m, Next.Area("IN-53")!.ResidentRate);
        Assert.Equal(0.0138m, Next.Area("IN-79")!.ResidentRate);
        Assert.Equal(0.0165m, Next.Area("IN-46")!.ResidentRate);
        Assert.Equal(0.0171m, Next.Area("IN-06")!.ResidentRate);
        Assert.Equal(0.029m, Next.Area("IN-49")!.Parameters.GetProperty("stateRate").GetDecimal());
    }

    [Fact]
    public void AZipCodeAndACensusKeyFindTheirCounty()
    {
        // The notice's own address is the Government Center at 46204 in Indianapolis, Marion County, Census county 18097; Allen County is 18003.
        Assert.Contains("IN-49", Real.Zips["46204"]);
        Assert.Contains("IN-49", Real.Census["county:18097"]);
        Assert.Contains("IN-02", Real.Census["county:18003"]);
    }
}
