using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class KyLocalTaxTests
{
    private static readonly KyLocalTax Tax = new();

    // Rates below are the sources' own: counties from KACo's 2026 payroll table, cities from the Secretary of State's district list.
    private static UsLocalAreaRates Area(string id, string name, decimal rate, decimal? nonresident = null, decimal? wageCap = null)
    {
        var area = new UsLocalAreaRates
        {
            Id = id,
            State = "KY",
            Name = name,
            Kind = "county",
            Family = "ky-occupational",
            ResidentRate = rate,
            NonresidentRate = nonresident ?? rate,
            CollectorId = id,
        };
        if (wageCap is { } cap)
        {
            area.Parameters = System.Text.Json.JsonDocument.Parse($"{{\"wageCap\":{cap}}}").RootElement.Clone();
        }

        return area;
    }

    private static readonly UsLocalAreaRates Adair = Area("KY-239", "Adair County", 0.005m);
    private static readonly UsLocalAreaRates Clark = Area("KY-35", "Clark County", 0.015m);
    private static readonly UsLocalAreaRates Winchester = Area("KY-183", "Winchester", 0.02m);
    private static readonly UsLocalAreaRates Hopkinsville = Area("KY-81", "Hopkinsville", 0.0195m);
    private static readonly UsLocalAreaRates Louisville = Area("KY-101", "Louisville Metro", 0.022m, 0.0145m);
    private static readonly UsLocalAreaRates Nelson = Area("KY-125", "Nelson County", 0.005m, wageCap: 15000m);

    private static UsPayrollRateTable Rates(params UsLocalAreaRates[] areas)
    {
        UsPayrollRateTable table = Edition(State("KY"));
        foreach (UsLocalAreaRates area in areas)
        {
            table.LocalAreas.Add(area);
            table.Collectors.Add(new UsCollector { Id = area.CollectorId, Name = area.Name + " occupational tax district" });
        }

        return table;
    }

    private static IReadOnlyList<UsTaxLine> Calculate(UsLocalAreaRates[] work, decimal wages, decimal bonus = 0m,
        UsLocalAreaRates[]? home = null, UsYearToDate? yearToDate = null) =>
        Tax.Calculate(new UsLocalTaxInput(Rates(work.Concat(home ?? []).Distinct().ToArray()), Employee("KY"), home ?? [], work, wages, bonus, 26,
            PayDate, 0m, 0m, yearToDate ?? new UsYearToDate(), null, null));

    [Fact]
    public void ItIsBuiltForKentuckyAndAsksTheEmployeeNothing()
    {
        Assert.Equal("KY", Tax.State);
        Assert.True(Tax.IsImplemented);
        Assert.Empty(Tax.FormFields);
    }

    [Fact]
    public void ACountyChargesItsPayrollRateOnTheWagesAndNamesItsCollector()
    {
        // KACo 2026 gives Adair County 0.50%: 2,000 x 0.005 = 10.00.
        UsTaxLine line = Assert.Single(Calculate([Adair], 2000m));

        Assert.Equal("local:KY-239", line.Code);
        Assert.Equal("Adair County occupational tax", line.Name);
        Assert.Equal("local:KY-239", line.AgencyId);
        Assert.Equal("Adair County occupational tax district", line.AgencyName);
        Assert.Equal(10.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Fact]
    public void ACityAndItsCountyEachChargeTheirOwnRate()
    {
        // Winchester 2% (Secretary of State list) and Clark County 1.50% (KACo) on 1,500: 30.00 and 22.50.
        IReadOnlyList<UsTaxLine> lines = Calculate([Winchester, Clark], 1500m);

        Assert.Equal(30.00m, Assert.Single(lines, l => l.Code == "local:KY-183").Employee);
        Assert.Equal(22.50m, Assert.Single(lines, l => l.Code == "local:KY-35").Employee);
    }

    [Fact]
    public void BonusPayIsTaxedWithTheRegularWages()
    {
        // Hopkinsville 1.95% on 1,000 pay and a 500 bonus: 1,500 x 0.0195 = 29.25.
        UsTaxLine line = Assert.Single(Calculate([Hopkinsville], 1000m, bonus: 500m));

        Assert.Equal(29.25m, line.Employee);
        Assert.Equal(1500m, line.TaxableWages);
    }

    [Fact]
    public void LouisvilleChargesTheResidentRateToAResidentAndTheNonResidentRateToOthers()
    {
        // 2.2% resident, 1.45% non-resident on 1,000: 22.00 and 14.50.
        Assert.Equal(22.00m, Assert.Single(Calculate([Louisville], 1000m, home: [Louisville])).Employee);
        Assert.Equal(14.50m, Assert.Single(Calculate([Louisville], 1000m)).Employee);
        Assert.Equal(14.50m, Assert.Single(Calculate([Louisville], 1000m, home: [Winchester])).Employee);
    }

    [Fact]
    public void AWageCapStopsTheTaxOnceTheYearsWagesReachIt()
    {
        // Nelson County 0.50% with a 15,000 cap: 2,000 pay with 14,000 already taxed charges 1,000 x 0.005 = 5.00.
        var earlier = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["local:KY-125"] = 14000m } };
        UsTaxLine capped = Assert.Single(Calculate([Nelson], 2000m, yearToDate: earlier));
        Assert.Equal(5.00m, capped.Employee);
        Assert.Equal(1000m, capped.TaxableWages);

        // With 10,000 taxed, all 2,000 fits under the cap: 10.00.
        var under = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["local:KY-125"] = 10000m } };
        Assert.Equal(10.00m, Assert.Single(Calculate([Nelson], 2000m, yearToDate: under)).Employee);

        // With the cap already reached nothing is charged.
        var reached = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["local:KY-125"] = 15000m } };
        Assert.Empty(Calculate([Nelson], 2000m, yearToDate: reached));
    }

    [Fact]
    public void AnAreaWithNoCapChargesEveryDollar()
    {
        var earlier = new UsYearToDate { TaxableWages = new Dictionary<string, decimal> { ["local:KY-239"] = 500000m } };

        Assert.Equal(10.00m, Assert.Single(Calculate([Adair], 2000m, yearToDate: earlier)).Employee);
    }

    [Fact]
    public void AHalfCentRoundsAwayFromZero()
    {
        // 1,001 x 0.005 = 5.005, which becomes 5.01.
        Assert.Equal(5.01m, Assert.Single(Calculate([Adair], 1001m)).Employee);
    }

    [Fact]
    public void NoWagesOrNoWorkAreaChargesNothing()
    {
        Assert.Empty(Calculate([Adair], 0m));

        // Kentucky taxes where the work is done, so a home area alone charges nothing.
        Assert.Empty(Calculate([], 1000m, home: [Winchester]));
    }

    [Fact]
    public void ThroughTheEngineTheLocalTaxIsTakenOnWagesAfterTheDeductionsLocalTaxAllows()
    {
        // A 10% 401(k) lowers 2,000 to 1,800 of local wages: Winchester 1,800 x 2% = 36.00.
        Employee employee = Employee("KY", us: new UsEmployee
        {
            WorkLocalAreaIds = ["KY-183"],
            Deductions = [new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 10m, IsPercentOfGross = true }],
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("KY", 0.04m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, Rates(Winchester), 2000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:KY-183");
        Assert.Equal(36.00m, line.Employee);
        Assert.Equal(1800m, line.TaxableWages);
        Assert.Equal("local:KY-183", line.AgencyId);
    }

    private static readonly UsPayrollRateTable Real = UsTestEditions.Load("2026-07");

    [Fact]
    public void TheEditionsAreasCarryTheSourcesRatesAndCollectors()
    {
        // KACo 2026: Adair 0.50%, Clark 1.50%, Fayette 2.25%; Secretary of State list: Winchester 2%, Louisville Metro 2.2% and 1.45%.
        Assert.Equal(0.005m, Real.Area("KY-239")!.ResidentRate);
        Assert.Equal(0.015m, Real.Area("KY-35")!.ResidentRate);
        Assert.Equal(0.0225m, Real.Area("KY-94")!.ResidentRate);
        Assert.Equal(0.02m, Real.Area("KY-183")!.ResidentRate);
        Assert.Equal(0.022m, Real.Area("KY-101")!.ResidentRate);
        Assert.Equal(0.0145m, Real.Area("KY-101")!.NonresidentRate);
        Assert.Equal("2.2% resident, 1.45% non-resident", new UsLocalAreaRates { ResidentRate = 0.022m, NonresidentRate = 0.0145m }.RateText);

        // The Secretary of State list notes a 15,000 cap on Nelson County's wages.
        Assert.Equal(15000m, Real.Area("KY-125")!.Parameters.GetProperty("wageCap").GetDecimal());

        List<UsLocalAreaRates> kentucky = Real.LocalAreas.Where(a => a.State == "KY").ToList();
        Assert.All(kentucky, a => Assert.Contains(Real.Collectors, c => c.Id == a.CollectorId));
        Assert.All(kentucky, a => Assert.StartsWith("KY-", a.Id));
        Assert.All(kentucky, a => Assert.True(a.ResidentRate > 0m && a.NonresidentRate > 0m));
    }

    [Fact]
    public void AZipCodeAndACensusKeyFindTheirAreas()
    {
        // The Secretary of State list gives Winchester's address in 40391 and Louisville Metro's in 40202; Adair County is Census county 21001.
        Assert.Contains("KY-183", Real.Zips["40391"]);
        Assert.Contains("KY-101", Real.Zips["40202"]);
        Assert.Contains("KY-239", Real.Census["county:21001"]);
        Assert.Contains("KY-101", Real.Census["place:2148006"]);
    }
}
