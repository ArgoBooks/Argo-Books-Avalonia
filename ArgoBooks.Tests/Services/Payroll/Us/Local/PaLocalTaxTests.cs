using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

// Rates are hand-entered from the DCED Real-Time Register; expected amounts are worked by hand in each test.
public class PaLocalTaxTests
{
    private static readonly PaLocalTax Tax = new();

    // Abbottstown Boro / Conewago Valley SD: 0.5% municipal + 1% school resident, 1% non-resident; LST $47 + $5.
    private static UsLocalAreaRates Abbottstown => Eit("PA-010201", "Abbottstown", 0.015m, 0.01m);

    // Pittsburgh City / Pittsburgh SD: 1% + 2% resident, 1% non-resident.
    private static UsLocalAreaRates Pittsburgh => Eit("PA-700102", "Pittsburgh", 0.03m, 0.01m);

    private static UsLocalAreaRates Eit(string id, string name, decimal resident, decimal nonresident) => new()
    {
        Id = id, State = "PA", Name = name, Kind = "eit", Family = "pa-eit",
        ResidentRate = resident, NonresidentRate = nonresident, CollectorId = "PA-COL-" + id,
    };

    private static UsLocalAreaRates Lst(string id, decimal annual, decimal threshold) => new()
    {
        Id = id, State = "PA", Name = id, Kind = "lst", Family = "pa-lst",
        FlatAmount = annual, FlatPer = "year", Threshold = threshold, CollectorId = "PA-COL-" + id,
    };

    private static IReadOnlyList<UsTaxLine> Run(UsLocalAreaRates[] home, UsLocalAreaRates[] work, decimal wages,
        decimal supplemental = 0m, int periods = 26, UsYearToDate? ytd = null)
    {
        var rates = new UsPayrollRateTable();
        foreach (UsLocalAreaRates a in home.Concat(work))
        {
            rates.Collectors.Add(new UsCollector { Id = a.CollectorId, Name = "Collector " + a.Id });
        }

        return Tax.Calculate(new UsLocalTaxInput(rates, new Employee(), home, work, wages, supplemental, periods,
            new DateTime(2026, 7, 15), 0m, wages + supplemental, ytd ?? new UsYearToDate(), null, null));
    }

    [Fact]
    public void IsImplementedForPennsylvania()
    {
        Assert.True(Tax.IsImplemented);
        Assert.Equal("PA", Tax.State);
    }

    [Fact]
    public void ResidentOnlyPaysTheTotalResidentRate()
    {
        // 2,000 x 1.5% = 30.00
        UsTaxLine line = Assert.Single(Run([Abbottstown], [], 2000m));

        Assert.Equal("local:PA-010201", line.Code);
        Assert.Equal(30.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
        Assert.Equal("local:PA-COL-PA-010201", line.AgencyId);
        Assert.Equal("Collector PA-010201", line.AgencyName);
    }

    [Fact]
    public void WorkOnlyPaysTheNonResidentRate()
    {
        // 2,000 x 1% = 20.00
        Assert.Equal(20.00m, Assert.Single(Run([], [Abbottstown], 2000m)).Employee);
    }

    [Fact]
    public void HigherResidentRateWinsAndIsPaidToTheWorkCollector()
    {
        // Lives in Pittsburgh (3%), works in Abbottstown (1% non-resident): 2,000 x 3% = 60.00.
        UsTaxLine line = Assert.Single(Run([Pittsburgh], [Abbottstown], 2000m));

        Assert.Equal(60.00m, line.Employee);
        Assert.Equal("local:PA-COL-PA-010201", line.AgencyId);
        Assert.Equal("Collector PA-010201", line.AgencyName);
    }

    [Fact]
    public void TheEarnedIncomeTaxIsCodedToTheResidentPsd()
    {
        // The employer's quarterly return lists each employee's resident PSD code (column 15), whichever rate wins.
        UsTaxLine residentRate = Assert.Single(Run([Pittsburgh], [Abbottstown], 2000m));
        UsTaxLine nonresidentRate = Assert.Single(Run([Abbottstown], [Eit("PA-510101", "Philadelphia", 0.03735m, 0.03425m)], 2000m));

        Assert.Equal("local:PA-700102", residentRate.Code);
        Assert.Equal("Pittsburgh", residentRate.Name);
        Assert.Equal("local:PA-010201", nonresidentRate.Code);
        Assert.Equal("Abbottstown", nonresidentRate.Name);
        Assert.Equal("local:PA-COL-PA-510101", nonresidentRate.AgencyId);
    }

    [Fact]
    public void HigherNonResidentRateWins()
    {
        // Lives in Abbottstown (1.5%), works where non-residents pay 3.425%: 2,000 x 3.425% = 68.50.
        UsLocalAreaRates work = Eit("PA-510101", "Philadelphia", 0.03735m, 0.03425m);

        Assert.Equal(68.50m, Assert.Single(Run([Abbottstown], [work], 2000m)).Employee);
    }

    [Fact]
    public void BonusPaysTheSameRate()
    {
        // (1,500 + 500) x 1.5% = 30.00
        UsTaxLine line = Assert.Single(Run([Abbottstown], [], 1500m, supplemental: 500m));

        Assert.Equal(30.00m, line.Employee);
        Assert.Equal(2000m, line.TaxableWages);
    }

    [Fact]
    public void RoundsToTheCent()
    {
        // 1,234.56 x 3.735% = 46.110816 -> 46.11
        UsLocalAreaRates philadelphia = Eit("PA-510101", "Philadelphia", 0.03735m, 0.03425m);

        Assert.Equal(46.11m, Assert.Single(Run([philadelphia], [], 1234.56m)).Employee);
    }

    [Fact]
    public void NoWagesOrNoRateChargesNothing()
    {
        Assert.Empty(Run([Abbottstown], [], 0m));
        Assert.Empty(Run([Eit("PA-X", "None", 0m, 0m)], [], 2000m));
    }

    [Fact]
    public void LstIsAnAnnualShareOfEachPay()
    {
        // 52 / 26 = 2.00 on biweekly pay of 1,000 (26,000 a year, over the 12,000 exemption).
        UsTaxLine line = Assert.Single(Run([], [Lst("PA-010201-LST", 52m, 12000m)], 1000m));

        Assert.Equal("local:PA-010201-LST", line.Code);
        Assert.Equal(2.00m, line.Employee);
    }

    [Fact]
    public void LstSplitsAcrossOtherPayFrequencies()
    {
        UsLocalAreaRates lst = Lst("PA-A-LST", 52m, 12000m);

        Assert.Equal(1.00m, Assert.Single(Run([], [lst], 1000m, periods: 52)).Employee);
        Assert.Equal(4.33m, Assert.Single(Run([], [lst], 2000m, periods: 12)).Employee); // 52 / 12 = 4.3333
        Assert.Equal(6.50m, Assert.Single(Run([], [Lst("PA-S-LST", 156m, 15600m)], 2000m, periods: 24)).Employee);
    }

    [Fact]
    public void LowPayUnderTheExemptionPaysNoLst()
    {
        // 400 x 26 = 10,400 is under 12,000.
        Assert.Empty(Run([], [Lst("PA-A-LST", 52m, 12000m)], 400m));
    }

    [Fact]
    public void LstOfTenDollarsOrLessIsTakenInFullOnTheYearsFirstPay()
    {
        UsLocalAreaRates lst = Lst("PA-B-LST", 10m, 0m);

        Assert.Equal(10.00m, Assert.Single(Run([], [lst], 1000m)).Employee);

        var paid = new UsYearToDate { Employee = new Dictionary<string, decimal> { ["local:PA-B-LST"] = 10m } };
        Assert.Empty(Run([], [lst], 1000m, ytd: paid));
    }

    [Fact]
    public void LstNeverExceedsTheAnnualAmount()
    {
        // 51 already paid of 52: only 1.00 is left although a share is 2.00.
        var paid = new UsYearToDate { Employee = new Dictionary<string, decimal> { ["local:PA-A-LST"] = 51m } };

        Assert.Equal(1.00m, Assert.Single(Run([], [Lst("PA-A-LST", 52m, 12000m)], 1000m, ytd: paid)).Employee);
    }

    [Fact]
    public void LstIsChargedAtTheWorkLocationOnly()
    {
        Assert.Empty(Run([Lst("PA-A-LST", 52m, 12000m)], [], 1000m));
    }

    [Fact]
    public void EitAndLstAreSeparateLines()
    {
        var lines = Run([Pittsburgh], [Abbottstown, Lst("PA-010201-LST", 52m, 12000m)], 2000m);

        Assert.Equal(60.00m, lines.Single(l => l.Code == "local:PA-700102").Employee);
        Assert.Equal(2.00m, lines.Single(l => l.Code == "local:PA-010201-LST").Employee);
    }

    [Fact]
    public void RunsThroughTheEngine()
    {
        // Lives in Pittsburgh (3%), works in Abbottstown with LST 52: 2,000 x 3% = 60.00 and 52 / 26 = 2.00.
        UsPayrollRateTable rates = UsEngineTestData.Edition(UsEngineTestData.State("PA"));
        UsLocalAreaRates work = Abbottstown;
        UsLocalAreaRates lst = Lst("PA-010201-LST", 52m, 12000m);
        rates.LocalAreas.AddRange([Pittsburgh, work, lst]);
        foreach (UsLocalAreaRates a in rates.LocalAreas)
        {
            rates.Collectors.Add(new UsCollector { Id = a.CollectorId, Name = "Collector " + a.Id });
        }

        Employee employee = UsEngineTestData.Employee("PA", us: new UsEmployee
        {
            HomeLocalAreaIds = ["PA-700102"],
            WorkLocalAreaIds = ["PA-010201", "PA-010201-LST"],
        });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("PA", 0.03m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(employee, rates, 2000m));

        Assert.Equal(60.00m, result.Taxes.Single(t => t.Code == "local:PA-700102").Employee);
        Assert.Equal(2.00m, result.Taxes.Single(t => t.Code == "local:PA-010201-LST").Employee);
    }

    [Fact]
    public void TheEditionsRegisterRatesAndZipLookupsAreLoaded()
    {
        // Register row 2026: Pittsburgh City / Pittsburgh SD, PSD 700102, 1% non-resident, 1% + 2% resident, LST 52, exempt under 12,000.
        UsPayrollRateTable edition = ArgoBooks.Tests.Services.Payroll.Us.UsTestEditions.Load("2026-07");
        UsLocalAreaRates pittsburgh = Assert.IsType<UsLocalAreaRates>(edition.Area("PA-700102"));
        UsLocalAreaRates lst = Assert.IsType<UsLocalAreaRates>(edition.Area("PA-700102-LST"));

        Assert.Equal(0.03m, pittsburgh.ResidentRate);
        Assert.Equal(0.01m, pittsburgh.NonresidentRate);
        Assert.Equal("3% resident, 1% non-resident", pittsburgh.RateText);
        Assert.Equal(52m, lst.FlatAmount);
        Assert.Equal(12000m, lst.Threshold);
        Assert.Equal("$52 per year", lst.RateText);

        // Philadelphia City: 3.425% non-resident, 3.735% resident from 07/01/2026, no LST.
        Assert.Equal(0.03735m, edition.Area("PA-510101")!.ResidentRate);
        Assert.Null(edition.Area("PA-510101-LST"));

        // Abbottstown (Census county subdivision 4200100116): 0.5% + 1% resident, 1% non-resident.
        var areas = new EditionLocalAreas(UsTestPayroll.Rates(edition), new DateTime(2026, 8, 14));
        UsLocalArea found = areas.ForCensus(["cousub:4200100116"]).Single(a => a.Kind == "eit");
        Assert.Equal("PA-010201", found.Id);
        Assert.Equal(0.015m, found.ResidentRate);
        Assert.Equal("1.5% resident, 1% non-resident", found.RateText);

        // Pittsburgh's ZIP 15201 lists both Pittsburgh areas.
        Assert.Contains(areas.ForZip("15201"), a => a.Id == "PA-700102");
        Assert.Contains(areas.ForZip("15201"), a => a.Id == "PA-700102-LST");
    }

    [Fact]
    public void The2027EditionHoldsTheOfficialRegisterRatesForJanuary2027()
    {
        // DCED Official Register as of 2026-12-15, effective 2027-01-01, read from the rows of each PSD code below.
        UsPayrollRateTable edition = ArgoBooks.Tests.Services.Payroll.Us.UsTestEditions.Load("2027-01");

        // Braddock Boro / Woodland Hills SD 721001: municipal resident 1.25% becomes 1.5% on 01/01/2027, plus 0.5% school = 2%; non-resident 1%.
        Assert.Equal(0.02m, edition.Area("PA-721001")!.ResidentRate);
        Assert.Equal(0.01m, edition.Area("PA-721001")!.NonresidentRate);

        // Darby Twp / Southeast Delco SD 231102: no EIT in 2026, 1% resident and 1% non-resident from 01/01/2027.
        Assert.Equal(0.01m, edition.Area("PA-231102")!.ResidentRate);
        Assert.Equal(0.01m, edition.Area("PA-231102")!.NonresidentRate);

        // East Marlborough Twp / Kennett Consolidated SD 150501: 0.5% municipal + 0.5% school = 1% resident, 1% non-resident from 01/01/2027.
        Assert.Equal(0.01m, edition.Area("PA-150501")!.ResidentRate);
        Assert.Equal(0.01m, edition.Area("PA-150501")!.NonresidentRate);

        // Elder Twp / Cambria Heights SD 110206: LST goes from $10 to $52 a year on 01/01/2027, exempt under 12,000.
        UsLocalAreaRates lst = Assert.IsType<UsLocalAreaRates>(edition.Area("PA-110206-LST"));
        Assert.Equal(52m, lst.FlatAmount);
        Assert.Equal(12000m, lst.Threshold);

        // Clymer Twp / Northern Tioga SD 590103: municipal LST $5 to $47 on 01/01/2027, so 47 + 5 = 52.
        Assert.Equal(52m, edition.Area("PA-590103-LST")!.FlatAmount);

        // Aliquippa City / Aliquippa SD: non-resident 1.2% is unchanged, only its date moved.
        // Philadelphia City 510101 keeps 3.425% / 3.735%.
        Assert.Equal(0.03735m, edition.Area("PA-510101")!.ResidentRate);
        Assert.Equal(0.03425m, edition.Area("PA-510101")!.NonresidentRate);
        // Pittsburgh City / Pittsburgh SD 700102 is unchanged at 1% + 2%.
        Assert.Equal(0.03m, edition.Area("PA-700102")!.ResidentRate);
    }
}
