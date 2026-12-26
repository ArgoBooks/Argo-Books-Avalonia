using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class MoLocalTaxTests
{
    private static readonly MoLocalTax Tax = new();

    private static UsPayrollRateTable Rates => UsTestEditions.Load("2026-07");

    private static UsLocalAreaRates Area(string id) => Rates.Area(id)!;

    private static IReadOnlyList<UsTaxLine> Calculate(decimal wages, decimal supplemental, string[] home, string[] work) =>
        Tax.Calculate(new UsLocalTaxInput(
            Rates, Employee("MO"), home.Select(Area).ToList(), work.Select(Area).ToList(), wages, supplemental, 26,
            new DateTime(2026, 7, 15), 0m, wages + supplemental, new UsYearToDate(), null, null));

    [Fact]
    public void IsImplementedForMissouri()
    {
        Assert.True(Tax.IsImplemented);
        Assert.Equal("MO", Tax.State);
    }

    [Fact]
    public void StLouisWorkTaxesWagesAtOnePercentAndChargesTheEmployerHalfAPercent()
    {
        // St. Louis page: 1% withholding, 0.5% payroll expense tax paid by the employer. 2,000.00 x 1% = 20.00; x 0.5% = 10.00.
        UsTaxLine line = Assert.Single(Calculate(2000m, 0m, [], ["MO-STL"]));

        Assert.Equal("local:MO-STL", line.Code);
        Assert.Equal("local:MO-STL-COLLECTOR", line.AgencyId);
        Assert.Equal(20.00m, line.Employee);
        Assert.Equal(10.00m, line.Employer);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Fact]
    public void BonusWagesAreTaxedAndAmountsRoundAwayFromZero()
    {
        // 1,234.56 + 500.00 = 1,734.56. x 1% = 17.3456 -> 17.35; x 0.5% = 8.6728 -> 8.67.
        UsTaxLine line = Assert.Single(Calculate(1234.56m, 500m, [], ["MO-STL"]));

        Assert.Equal(17.35m, line.Employee);
        Assert.Equal(8.67m, line.Employer);
    }

    [Fact]
    public void KansasCityWorkTaxesAtOnePercentWithNoEmployerShare()
    {
        // Kansas City: one percent earnings tax. 3,000.00 x 1% = 30.00.
        UsTaxLine line = Assert.Single(Calculate(3000m, 0m, [], ["MO-KC"]));

        Assert.Equal("local:MO-KC", line.Code);
        Assert.Equal("local:MO-KC-REVENUE", line.AgencyId);
        Assert.Equal(30.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
    }

    [Fact]
    public void ResidentWhoWorksInTheSameCityIsTaxedOnce()
    {
        // 1,000.00 x 1% = 10.00, not 20.00.
        UsTaxLine line = Assert.Single(Calculate(1000m, 0m, ["MO-KC"], ["MO-KC"]));

        Assert.Equal(10.00m, line.Employee);
    }

    [Fact]
    public void LivingInACityButWorkingElsewhereWithholdsNothing()
    {
        // The pages require withholding for work in the city; a resident working outside files the city return themselves.
        Assert.Empty(Calculate(1000m, 0m, ["MO-STL"], []));
        Assert.Empty(Calculate(1000m, 0m, [], []));
    }

    [Fact]
    public void ResidentOfOneCityWorkingInTheOtherPaysTheWorkCityOnly()
    {
        // Lives in St. Louis, works in Kansas City: 1,500.00 x 1% = 15.00 to Kansas City, no employer share.
        UsTaxLine line = Assert.Single(Calculate(1500m, 0m, ["MO-STL"], ["MO-KC"]));

        Assert.Equal("local:MO-KC", line.Code);
        Assert.Equal(15.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
    }

    [Fact]
    public void NoWagesChargeNothing()
    {
        Assert.Empty(Calculate(0m, 0m, [], ["MO-STL"]));
    }

    [Fact]
    public void TheEngineChargesStLouisWorkWagesWithTheEmployerShare()
    {
        // 1,000.00 gross, no deductions: St. Louis 1,000.00 x 1% = 10.00 from the employee and x 0.5% = 5.00 from the employer.
        UsPayrollRateTable rates = Edition(State("MO"));
        rates.LocalAreas.AddRange(Rates.LocalAreas);
        rates.Collectors.AddRange(Rates.Collectors);
        Employee employee = Employee("MO", us: new UsEmployee { WorkLocalAreaIds = ["MO-STL"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("MO", 0.03m)), new FakeLocals(new MoLocalTax()));

        UsPayResult result = engine.Calculate(Input(employee, rates, 1000m));

        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:MO-STL");
        Assert.Equal(10.00m, line.Employee);
        Assert.Equal(5.00m, line.Employer);
    }

    [Fact]
    public void ThePayrollExpenseTaxIsOnPayBeforeDeferralsAndCafeteriaPlans()
    {
        // 2,000.00 gross with a 200.00 401(k) and a 100.00 Section 125 deduction. RSMo 92.113 leaves both out of the earnings tax:
        // 1,700.00 x 1% = 17.00. St. Louis lists both as taxable for the payroll expense tax: 2,000.00 x 0.5% = 10.00.
        UsPayrollRateTable rates = Edition(State("MO"));
        rates.LocalAreas.AddRange(Rates.LocalAreas);
        rates.Collectors.AddRange(Rates.Collectors);
        Employee employee = Employee("MO", us: new UsEmployee
        {
            WorkLocalAreaIds = ["MO-STL"],
            Deductions =
            [
                new UsDeduction { Kind = UsDeductionKind.Traditional401k, Amount = 200m },
                new UsDeduction { Kind = UsDeductionKind.Section125Health, Amount = 100m },
            ],
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("MO", 0.03m)), new FakeLocals(new MoLocalTax()));

        UsTaxLine line = Assert.Single(engine.Calculate(Input(employee, rates, 2000m)).Taxes, t => t.Code == "local:MO-STL");

        Assert.Equal(1700m, line.TaxableWages);
        Assert.Equal(17.00m, line.Employee);
        Assert.Equal(10.00m, line.Employer);
    }

    [Fact]
    public void ZipAndCensusLookupsFindTheCityAreas()
    {
        // Census place relationship file: ZCTA 64106 overlaps Kansas City (place 2938000), ZCTA 63101 overlaps St. Louis (place 2965000).
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        UsPayrollRateTable mo = Rates;
        edition.LocalAreas.AddRange(mo.LocalAreas);
        edition.Collectors.AddRange(mo.Collectors);
        foreach ((string zip, List<string> ids) in mo.Zips)
        {
            edition.Zips[zip] = ids;
        }

        foreach ((string key, List<string> ids) in mo.Census)
        {
            edition.Census[key] = ids;
        }

        var areas = new EditionLocalAreas(UsTestPayroll.Rates(edition), UsTestPayroll.AreasDate);

        UsLocalArea kansasCity = Assert.Single(areas.ForZip("64106"), a => a.Id == "MO-KC");
        Assert.Equal("1%", kansasCity.RateText);
        Assert.Equal("City of Kansas City, Missouri Revenue Division", kansasCity.CollectorName);
        Assert.Contains(areas.ForZip("63101"), a => a.Id == "MO-STL");
        Assert.Equal("MO-STL", Assert.Single(areas.ForCensus(["place:2965000"])).Id);
        Assert.Equal("MO-KC", Assert.Single(areas.ForCensus(["place:2938000"])).Id);
    }
}
