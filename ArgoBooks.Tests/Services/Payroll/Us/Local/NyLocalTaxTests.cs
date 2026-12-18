using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

/// <summary>Expected values come from the worked examples in NYS-50-T-NYC and NYS-50-T-Y (1/26) or from hand arithmetic on their published tables.</summary>
public class NyLocalTaxTests
{
    private static readonly UsPayrollRateTable Rates = UsTestEditions.Load("2026-07");
    private static readonly NyLocalTax Tax = new();

    private static UsLocalAreaRates Area(string id) => Rates.Area(id) ?? throw new InvalidOperationException(id);

    private static UsStateForm Form(string status = "single", int nycAllowances = 0, int yonkersAllowances = 0, decimal nycExtra = 0m, decimal yonkersExtra = 0m) => new()
    {
        Fields =
        {
            ["filingStatus"] = status,
            ["nycAllowances"] = nycAllowances.ToString(),
            ["yonkersAllowances"] = yonkersAllowances.ToString(),
            ["nycAdditional"] = nycExtra.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["yonkersAdditional"] = yonkersExtra.ToString(System.Globalization.CultureInfo.InvariantCulture),
        },
    };

    private static IReadOnlyList<UsTaxLine> Run(string[] home, string[] work, decimal wages, int periods, UsStateForm? form, decimal bonus = 0m) =>
        Tax.Calculate(new UsLocalTaxInput(
            Rates, UsEngineTestData.Employee("NY"),
            home.Select(Area).ToList(), work.Select(Area).ToList(),
            wages, bonus, periods, new DateTime(2026, 8, 14), 0m, wages + bonus, new UsYearToDate(), form, null));

    private static decimal Nyc(decimal wages, int periods, UsStateForm form, decimal bonus = 0m) =>
        Assert.Single(Run(["NY-NYC"], [], wages, periods, form, bonus)).Employee;

    private static decimal Yonkers(decimal wages, int periods, UsStateForm form, bool resident = true, decimal bonus = 0m) =>
        Assert.Single(Run(resident ? ["NY-YONKERS"] : [], resident ? [] : ["NY-YONKERS"], wages, periods, form, bonus)).Employee;

    [Theory]
    [InlineData(400, 52, "single", 3, 6.11)] // NYS-50-T-NYC page 27, single example 1
    [InlineData(5000, 24, "single", 1, 188.80)] // page 27, single example 2
    [InlineData(50000, 12, "single", 3, 2070.50)] // page 27, single example 3
    [InlineData(400, 52, "married", 4, 5.17)] // page 27, married example 1
    [InlineData(5000, 24, "married", 3, 184.37)] // page 27, married example 2
    [InlineData(50000, 12, "married", 3, 2068.73)] // page 27, married example 3
    public void NewYorkCityMatchesTheGuidesExactCalculationExamples(decimal wages, int periods, string status, int allowances, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Nyc(wages, periods, Form(status, nycAllowances: allowances)));

    [Fact]
    public void NewYorkCityBiweeklyUsesTheBiweeklyTable()
    {
        // Single, 0 allowances: 2000 - 192.30 = 1807.70; (1807.70 - 962) x 0.0415 + 30.12 = 65.2155.
        Assert.Equal(65.22m, Nyc(2000m, 26, Form()));
    }

    [Fact]
    public void NewYorkCityQuarterlyConvertsThroughTheMonthlyTable()
    {
        // 6750 / 3 = 2250; married, 2 allowances: 2250 - 624.90 = 1625.10; (1625.10 - 1250) x 0.0395 + 32.33 = 47.14645; x 3 = 141.44.
        Assert.Equal(141.44m, Nyc(6750m, 4, Form("married", nycAllowances: 2)));
    }

    [Fact]
    public void NewYorkCityWithholdsNothingBelowTheAllowance()
    {
        Assert.Equal(0m, Nyc(90m, 52, Form()));
    }

    [Fact]
    public void NewYorkCityTaxesABonusAtTheSupplementalRateAndAddsTheEmployeesExtraAmount()
    {
        // 1000 x 0.0425 = 42.50; the 25.00 extra is the IT-2104 line 4 amount.
        Assert.Equal(42.50m, Nyc(0m, 26, Form(), bonus: 1000m));
        Assert.Equal(67.50m, Nyc(0m, 26, Form(nycExtra: 25m), bonus: 1000m));
    }

    [Fact]
    public void NewYorkCityChargesResidentsOnlyAndPaysTheStateDepartment()
    {
        UsTaxLine line = Assert.Single(Run(["NY-NYC"], ["NY-NYC"], 400m, 52, Form("single", 3)));
        Assert.Equal("local:NY-NYC", line.Code);
        Assert.Equal("local:NY-DTF", line.AgencyId);
        Assert.Equal(400m, line.TaxableWages);

        Assert.Empty(Run([], ["NY-NYC"], 400m, 52, Form("single", 3)));
    }

    [Theory]
    [InlineData(400, 52, "single", 3, 1.34)] // NYS-50-T-Y page 16, single example 1
    [InlineData(5000, 24, "single", 1, 43.30)] // page 16, single example 2
    [InlineData(50000, 12, "single", 3, 599.08)] // page 16, single example 3
    [InlineData(400, 52, "married", 4, 1.12)] // page 18, married example 1
    [InlineData(5000, 24, "married", 3, 41.56)] // page 18, married example 2
    [InlineData(50000, 12, "married", 3, 606.70)] // page 18, married example 3
    public void YonkersResidentsMatchTheGuidesExactCalculationExamples(decimal wages, int periods, string status, int allowances, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Yonkers(wages, periods, Form(status, yonkersAllowances: allowances)));

    [Theory]
    [InlineData(400, 52, "single", 3, 1.31)] // NYS-50-T-Y (1/27), single example 1: net 199.95, line 2: 36.95 x .0430 = 1.59 + 6.21 = 7.80 x .1675
    [InlineData(5000, 24, "single", 1, 42.53)] // single example 2: net 4650.00, line 7: 165.00 x .0744 = 12.27 + 241.63 = 253.90 x .1675
    [InlineData(50000, 12, "single", 3, 599.08)] // single example 3: net 49133.40, line 10: 27016.40 x .0735 + 1590.92 = 3576.63 x .1675
    [InlineData(400, 52, "married", 4, 1.09)] // married example 1: net 170.10, line 2: 7.10 x .0430 = .31 + 6.21 = 6.52 x .1675
    [InlineData(5000, 24, "married", 3, 40.80)] // married example 2: net 4543.80, line 7: 58.80 x .0697 = 4.10 + 239.50 = 243.60 x .1675
    [InlineData(50000, 12, "married", 3, 606.69)] // married example 3: net 49087.60, line 11: 17987.60 x .0735 + 2299.92 = 3622.01 x .1675
    public void Yonkers2027ResidentsMatchTheJanuary2027GuideExamples(decimal wages, int periods, string status, int allowances, double expected)
    {
        UsPayrollRateTable next = UsTestEditions.Load("2027-01");
        UsLocalAreaRates yonkers = next.Area("NY-YONKERS") ?? throw new InvalidOperationException("NY-YONKERS");
        UsTaxLine line = Assert.Single(Tax.Calculate(new UsLocalTaxInput(
            next, UsEngineTestData.Employee("NY"), [yonkers], [],
            wages, 0m, periods, new DateTime(2027, 2, 1), 0m, wages, new UsYearToDate(), Form(status, yonkersAllowances: allowances), null)));
        Assert.Equal(Math.Round((decimal)expected, 2), line.Employee);
    }

    [Fact]
    public void YonkersBiweeklyUsesTheBiweeklyTable()
    {
        // Single, 0 allowances: 2000 - 284.60 = 1715.40; ((1715.40 - 535) x 0.054 + 22.54) x 0.1675 = 14.4527.
        Assert.Equal(14.45m, Yonkers(2000m, 26, Form()));
    }

    [Fact]
    public void YonkersTopIncomeRatesMethodTakesOverAboveTheTableLimit()
    {
        // Single monthly, 0 allowances: net 99383.30 is over 89796; annualized 1192599.60 x 0.1045 / 12 x 0.1675 = 1739.58.
        Assert.Equal(1739.58m, Yonkers(100000m, 12, Form()));

        // Married monthly: net 249337.50 is over 179613; annualized 2992050 is over 2155350, so the same 0.1045 band: 4364.34.
        Assert.Equal(4364.34m, Yonkers(250000m, 12, Form("married")));
    }

    [Theory]
    [InlineData(75, 52, 0)] // NYS-50-T-Y page 24, Method VII example 1
    [InlineData(200, 52, 0.81)] // example 2: (200 - 38) x 0.005
    [InlineData(400, 24, 1.38)] // example 3: (400 - 125) x 0.005
    [InlineData(1000, 12, 4.17)] // monthly line 3: (1000 - 167) x 0.005 = 4.165
    [InlineData(300, 12, 0)] // monthly line 1, no tax
    [InlineData(3000, 12, 15)] // monthly line 5: no exclusion, 3000 x 0.005
    public void YonkersNonresidentsUseTheExclusionTable(decimal wages, int periods, double expected) =>
        Assert.Equal(Math.Round((decimal)expected, 2), Yonkers(wages, periods, Form(), resident: false));

    [Fact]
    public void YonkersNonresidentQuarterlyConvertsThroughTheMonthlyTable()
    {
        // 6750 / 3 = 2250 is on monthly line 4 (1667 to 2500, 83 excluded): 2167 x 0.005 = 10.835; x 3 = 32.505.
        Assert.Equal(32.51m, Yonkers(6750m, 4, Form(), resident: false));
    }

    [Fact]
    public void YonkersBonusesUseTheSupplementalRates()
    {
        Assert.Equal(19.60m, Yonkers(0m, 26, Form(), bonus: 1000m)); // 1000 x 0.0195975 = 19.5975
        Assert.Equal(5.00m, Yonkers(0m, 26, Form(), resident: false, bonus: 1000m)); // 1000 x 0.005
    }

    [Fact]
    public void YonkersResidentWorkingInYonkersPaysOnlyTheResidentSurcharge()
    {
        UsTaxLine line = Assert.Single(Run(["NY-YONKERS"], ["NY-YONKERS"], 400m, 52, Form("single", 0, 3)));
        Assert.Equal(1.34m, line.Employee);
        Assert.Equal("local:NY-YONKERS", line.Code);
    }

    [Fact]
    public void ALineWithNoAreaChosenIsEmpty() =>
        Assert.Empty(Run([], [], 400m, 52, Form()));

    [Fact]
    public void TheEmployeesStateFormSuppliesTheFilingStatusAndYonkersAllowancesWhenTheyHaveNoLocalForm()
    {
        var employee = UsEngineTestData.Employee("NY", us: new UsEmployee
        {
            StateForm = new UsStateForm { Fields = { [UsStateForm.FilingStatusKey] = "married", [UsStateForm.AllowancesKey] = "4" } },
        });
        var input = new UsLocalTaxInput(Rates, employee, [Area("NY-YONKERS")], [], 400m, 0m, 52, new DateTime(2026, 8, 14), 0m, 400m,
            new UsYearToDate(), null, null);

        Assert.Equal(1.12m, Assert.Single(Tax.Calculate(input)).Employee); // the married 4 allowance example
    }

    [Fact]
    public void ZipAndCensusLookUpTheCityAreas()
    {
        var areas = new EditionLocalAreas(UsTestPayroll.Rates(Rates), new DateTime(2026, 8, 14));

        Assert.Contains("NY-NYC", areas.ForZip("10001").Select(a => a.Id));
        Assert.Contains("NY-YONKERS", areas.ForZip("10701").Select(a => a.Id));
        Assert.Contains("NY-NYC", areas.ForCensus(["place:3651000"]).Select(a => a.Id));
        Assert.Contains("NY-YONKERS", areas.ForCensus(["place:3684000"]).Select(a => a.Id));
        Assert.Empty(areas.ForZip("12207"));
    }

    [Fact]
    public void TheAreasCarryTheirCollectorAndRateText()
    {
        UsLocalAreaRates nyc = Area("NY-NYC");
        UsLocalAreaRates yonkers = Area("NY-YONKERS");

        Assert.Equal("NY-DTF", nyc.CollectorId);
        Assert.Contains(Rates.Collectors, c => c.Id == "NY-DTF" && c.Deposits.Count > 0);
        Assert.Equal("4.25% resident, 0% non-resident", nyc.RateText);
        Assert.Equal("16.75% resident, 0.5% non-resident", yonkers.RateText);
    }

    [Fact]
    public void TheEngineRunsNewYorkCityTax()
    {
        UsPayrollRateTable edition = UsEngineTestData.Edition(UsEngineTestData.State("NY"));
        edition.LocalAreas.AddRange(Rates.LocalAreas.Where(a => a.State == "NY"));
        edition.Collectors.AddRange(Rates.Collectors.Where(c => c.Id == "NY-DTF"));
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("NY", 0.04m)), new FakeLocals(new NyLocalTax()));
        var us = new UsEmployee { HomeLocalAreaIds = ["NY-NYC"], LocalForms = { ["NY"] = Form("single", 3) } };

        UsPayResult result = engine.Calculate(UsEngineTestData.Input(UsEngineTestData.Employee("NY", us: us), edition, 1000m));

        // Biweekly single, 3 allowances: 1000 - (192.30 + 3 x 38.50) = 692.20; (692.20 - 577) x 0.0395 + 14.92 = 19.4704.
        UsTaxLine line = Assert.Single(result.Taxes, t => t.Code == "local:NY-NYC");
        Assert.Equal(19.47m, line.Employee);
    }
}
