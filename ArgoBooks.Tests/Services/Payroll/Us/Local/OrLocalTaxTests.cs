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

// Rates and the $200,000 / $400,000 withholding floors come from the Portland Revenue withholding page and the Multnomah and Metro FAQs; each expected figure is worked by hand in its comment.
public class OrLocalTaxTests
{
    private static readonly OrLocalTax Tax = new();

    private static UsPayrollRateTable Rates => UsTestEditions.Load("2026-07");

    private static UsLocalAreaRates Area(string id) => Rates.Area(id) ?? throw new InvalidOperationException(id);

    private static UsStateForm Form(params (string Key, string Value)[] fields) =>
        new() { Fields = fields.ToDictionary(f => f.Key, f => f.Value) };

    private static IReadOnlyList<UsTaxLine> Run(decimal wages, string work = "OR", string[]? areas = null, decimal supplemental = 0m,
        int periods = 26, UsStateForm? form = null)
    {
        UsLocalAreaRates[] workAreas = (areas ?? []).Select(Area).ToArray();
        return Tax.Calculate(new UsLocalTaxInput(Rates, Employee(work), [], workAreas, wages, supplemental, periods, PayDate, 0m, wages,
            new UsYearToDate(), form, null));
    }

    private static UsTaxLine Line(IReadOnlyList<UsTaxLine> lines, string areaId) => Assert.Single(lines, l => l.Code == $"local:{areaId}");

    [Fact]
    public void StatewideTransit_IsOneTenthOfOnePercentOfOregonWages()
    {
        // 2,500 x 0.001 = 2.50.
        UsTaxLine line = Line(Run(2500m), "OR-STT");

        Assert.Equal(2.50m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal(2500m, line.TaxableWages);
        Assert.Equal("local:OR-DOR", line.AgencyId);
        Assert.Equal("Oregon Department of Revenue", line.AgencyName);
    }

    [Fact]
    public void StatewideTransit_RoundsToTheCentAndIncludesBonus()
    {
        // (1,234.56 + 1,000) x 0.001 = 2.23456, which rounds to 2.23.
        Assert.Equal(2.23m, Line(Run(1234.56m, supplemental: 1000m), "OR-STT").Employee);
    }

    [Fact]
    public void StatewideTransit_IsNotChargedWhenTheEmployeeWorksOutsideOregon()
    {
        // The DOR page: an out-of-state employer may withhold as a courtesy but is not required to.
        Assert.Empty(Run(2500m, work: "WA"));
    }

    // DOR 150-211-503 (Rev. 11-18-25): TriMet 0.008237 and Lane Transit 0.0080 from 1/1/26, imposed on the employer only, paid quarterly with Form OQ.
    [Theory]
    [InlineData("OR-TRIMET", "20.59")]
    [InlineData("OR-LTD", "20.00")]
    public void DistrictTransit_IsPaidByTheEmployerOnPayForWorkInTheDistrict(string areaId, string employer)
    {
        // TriMet 2,500 x 0.008237 = 20.5925, which rounds to 20.59; Lane Transit 2,500 x 0.008 = 20.00.
        UsTaxLine line = Line(Run(2500m, areas: [areaId]), areaId);

        Assert.Equal(0m, line.Employee);
        Assert.Equal(decimal.Parse(employer, System.Globalization.CultureInfo.InvariantCulture), line.Employer);
        Assert.Equal("local:OR-DOR-DISTRICT", line.AgencyId);
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void DistrictTransit_IsInBothEditions_AndReadsAsAnEmployerRate(string edition)
    {
        UsPayrollRateTable rates = UsTestEditions.Load(edition);

        Assert.Equal("0.8237% paid by the employer", rates.Area("OR-TRIMET")!.RateText);
        Assert.Equal("0.8% paid by the employer", rates.Area("OR-LTD")!.RateText);
        UsCollector collector = Assert.Single(rates.Collectors, c => c.Id == "OR-DOR-DISTRICT");
        Assert.Equal(UsDepositFrequency.Quarterly, Assert.Single(collector.Deposits).Frequency);
    }

    [Fact]
    public void MetroShs_WithholdsOnePercentOfPayAboveTwoHundredThousandAYear()
    {
        // 10,000 x 26 = 260,000; 1% x (260,000 - 200,000) = 600 a year; 600 / 26 = 23.0769, which is 23.08.
        UsTaxLine line = Line(Run(10000m, areas: ["OR-METRO"]), "OR-METRO");

        Assert.Equal(23.08m, line.Employee);
        Assert.Equal("local:OR-PORTLAND", line.AgencyId);
        Assert.Equal("City of Portland Revenue Division", line.AgencyName);
    }

    [Fact]
    public void MetroShs_IsNotWithheldBelowTwoHundredThousandAYear()
    {
        // 7,000 x 26 = 182,000, under the floor.
        Assert.DoesNotContain(Run(7000m, areas: ["OR-METRO"]), l => l.Code == "local:OR-METRO");
    }

    [Fact]
    public void MetroShs_OptOutStopsWithholding()
    {
        Assert.DoesNotContain(Run(10000m, areas: ["OR-METRO"], form: Form(("shsChoice", "out"))), l => l.Code == "local:OR-METRO");
    }

    [Fact]
    public void MetroShs_OptInWithdrawsTheEmployeesYearlyAmountEvenBelowTheFloor()
    {
        // 1,300 a year / 26 pays = 50.00.
        UsTaxLine line = Line(Run(5000m, areas: ["OR-METRO"], form: Form(("shsChoice", "in"), ("shsAnnualAmount", "1300"))), "OR-METRO");

        Assert.Equal(50.00m, line.Employee);
    }

    [Fact]
    public void MetroShs_BonusIsTaxedOnlyWhenBasePayIsAboveTheFloor()
    {
        // Base 10,000 x 26 = 260,000 is above 200,000: 23.08 plus 1% x 5,000 = 50.00 gives 73.08. Base 7,000 x 26 = 182,000 is below, so its 50,000 bonus is not withheld on.
        Assert.Equal(73.08m, Line(Run(10000m, areas: ["OR-METRO"], supplemental: 5000m), "OR-METRO").Employee);
        Assert.DoesNotContain(Run(7000m, areas: ["OR-METRO"], supplemental: 50000m), l => l.Code == "local:OR-METRO");
    }

    [Fact]
    public void MetroShs_IsNotWithheldWhenTheEmployeeDoesNotWorkInTheDistrict()
    {
        Assert.DoesNotContain(Run(10000m, areas: []), l => l.Code == "local:OR-METRO");
    }

    [Fact]
    public void MultnomahPfa_MatchesTheCountysFiveHundredThousandExample()
    {
        // The county's letter to employers: 500,000 pays 0 on the first 200,000, 1.5% on the next 200,000 (3,000) and 3% on the last 100,000 (3,000), 6,000 in all. One pay period a year.
        UsTaxLine line = Line(Run(500000m, areas: ["OR-MULT"], periods: 1), "OR-MULT");

        Assert.Equal(6000.00m, line.Employee);
    }

    [Fact]
    public void MultnomahPfa_UsesTheLowerRateBetweenTheTwoFloors()
    {
        // 25,000 x 12 = 300,000; 1.5% x 100,000 = 1,500 a year; 1,500 / 12 = 125.00.
        Assert.Equal(125.00m, Line(Run(25000m, areas: ["OR-MULT"], periods: 12), "OR-MULT").Employee);
    }

    [Fact]
    public void MultnomahPfa_SplitsTheYearlyTaxEvenly()
    {
        // 20,000 x 26 = 520,000; 1.5% x 200,000 = 3,000 plus 3% x 120,000 = 3,600 is 6,600 a year; 6,600 / 26 = 253.846, which is 253.85.
        Assert.Equal(253.85m, Line(Run(20000m, areas: ["OR-MULT"]), "OR-MULT").Employee);
    }

    [Fact]
    public void MultnomahPfa_OptInAmountAndOptOutAreHonoured()
    {
        Assert.Equal(26.00m, Line(Run(3000m, areas: ["OR-MULT"], form: Form(("pfaChoice", "in"), ("pfaAnnualAmount", "676"))), "OR-MULT").Employee);
        Assert.DoesNotContain(Run(20000m, areas: ["OR-MULT"], form: Form(("pfaChoice", "out"))), l => l.Code == "local:OR-MULT");
    }

    [Fact]
    public void BothDistrictTaxesAndTransitRunTogether()
    {
        IReadOnlyList<UsTaxLine> lines = Run(10000m, areas: ["OR-METRO", "OR-MULT"]);

        // Transit 10.00; Metro 23.08; PFA 1.5% x 60,000 = 900 / 26 = 34.615, which is 34.62.
        Assert.Equal(10.00m, Line(lines, "OR-STT").Employee);
        Assert.Equal(23.08m, Line(lines, "OR-METRO").Employee);
        Assert.Equal(34.62m, Line(lines, "OR-MULT").Employee);
    }

    [Fact]
    public void FormHasTheMetroAndCountyOptInFields()
    {
        Assert.Equal(["shsChoice", "shsAnnualAmount", "pfaChoice", "pfaAnnualAmount"], Tax.FormFields.Select(f => f.Key));
    }

    [Fact]
    public void Engine_ChargesTheOregonLocalTaxesOnAPayRun()
    {
        UsPayrollRateTable rates = Edition(State("OR"));
        rates.LocalAreas.AddRange(Rates.LocalAreas.Where(a => a.State == "OR"));
        rates.Collectors.AddRange(Rates.Collectors.Where(c => c.Id.StartsWith("OR-")));
        Employee employee = Employee("OR", us: new UsEmployee { WorkLocalAreaIds = ["OR-METRO", "OR-MULT"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("OR", 0.05m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, rates, 10000m));

        Assert.Equal(10.00m, Assert.Single(result.Taxes, t => t.Code == "local:OR-STT").Employee);
        Assert.Equal(23.08m, Assert.Single(result.Taxes, t => t.Code == "local:OR-METRO").Employee);
        Assert.Equal(34.62m, Assert.Single(result.Taxes, t => t.Code == "local:OR-MULT").Employee);
    }

    [Fact]
    public void ZipAndCensusLookupFindMultnomahCounty()
    {
        // 97201 is the ZIP of the Portland Revenue Division's office at 111 SW Columbia Street; 41051 is Multnomah County's Census id.
        Assert.Contains("OR-MULT", Rates.Zips["97201"]);
        Assert.Contains("OR-MULT", Rates.Census["county:41051"]);
        Assert.DoesNotContain("OR-STT", Rates.Zips["97201"]);
    }

    [Fact]
    public void EveryAreaHasACollectorAndRateText()
    {
        Assert.Equal("0.1%", Area("OR-STT").RateText);
        Assert.Equal("1%", Area("OR-METRO").RateText);
        Assert.Equal("1.5%", Area("OR-MULT").RateText);
        Assert.All(Rates.LocalAreas.Where(a => a.State == "OR"), a => Assert.Contains(Rates.Collectors, c => c.Id == a.CollectorId));
    }
}
