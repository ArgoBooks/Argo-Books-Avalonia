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

// Weekly fees: Huntington 5.00 (Article 772.04), Morgantown 3.00 (Article 745.3), Parkersburg 2.50 (fees page), Wheeling 2.00 (Article 797.04).
public class WvLocalTaxTests
{
    private static readonly WvLocalTax Tax = new();

    private static UsPayrollRateTable Loaded(string fileId = "2026-07") => UsTestEditions.Load(fileId);

    private static UsLocalAreaRates Area(string id, string fileId = "2026-07") =>
        Loaded(fileId).Area(id) ?? throw new InvalidOperationException(id);

    private static IReadOnlyList<UsTaxLine> Run(string work, int periods, decimal wages = 1000m, UsStateForm? form = null, string? home = null) =>
        Tax.Calculate(new UsLocalTaxInput(Loaded(), new Employee(), home == null ? [] : [Area(home)], [Area(work)],
            wages, 0m, periods, new DateTime(2026, 7, 15), 0m, wages, new UsYearToDate(), form, null));

    [Fact]
    public void WheelingWeeklyIsTwoDollarsForTheWeek()
    {
        // 2.00 per week x 1 week.
        UsTaxLine line = Assert.Single(Run("WV-WHEELING", 52));

        Assert.Equal(2.00m, line.Employee);
        Assert.Equal(0m, line.Employer);
        Assert.Equal("local:WV-WHEELING", line.Code);
        Assert.Equal("local:WV-WHEELING", line.AgencyId);
        Assert.Equal("City of Wheeling Finance Department", line.AgencyName);
    }

    [Theory]
    [InlineData("WV-WHEELING", 26, "4.00")]       // 2.00 x 2 weeks
    [InlineData("WV-MORGANTOWN", 26, "6.00")]     // 3.00 x 2 weeks
    [InlineData("WV-PARKERSBURG", 26, "5.00")]    // 2.50 x 2 weeks
    [InlineData("WV-HUNTINGTON", 26, "10.00")]    // 5.00 x 2 weeks
    [InlineData("WV-MORGANTOWN", 52, "3.00")]     // 3.00 x 1 week
    [InlineData("WV-WHEELING", 24, "4.33")]       // 2.00 x 52/24 = 4.3333
    [InlineData("WV-PARKERSBURG", 24, "5.42")]    // 2.50 x 52/24 = 5.41666
    [InlineData("WV-WHEELING", 12, "8.67")]       // 2.00 x 52/12 = 8.6666
    [InlineData("WV-HUNTINGTON", 12, "21.67")]    // 5.00 x 52/12 = 21.6666
    [InlineData("WV-MORGANTOWN", 12, "13.00")]    // 3.00 x 52/12 = 13.0000
    public void FeeIsTheWeeklyAmountTimesTheWeeksInThePayPeriod(string area, int periods, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Assert.Single(Run(area, periods)).Employee);
    }

    [Fact]
    public void FeeDoesNotDependOnHowMuchIsPaid()
    {
        Assert.Equal(4.00m, Assert.Single(Run("WV-WHEELING", 26, wages: 50m)).Employee);
        Assert.Equal(4.00m, Assert.Single(Run("WV-WHEELING", 26, wages: 25000m)).Employee);
    }

    [Fact]
    public void NoPayMeansNoFee()
    {
        Assert.Empty(Run("WV-WHEELING", 26, wages: 0m));
    }

    [Fact]
    public void PriorPaymentFormStopsTheFee()
    {
        var form = new UsStateForm { Fields = { [WvLocalTax.PriorPaymentKey] = "true" } };

        Assert.Empty(Run("WV-MORGANTOWN", 26, form: form));
        Assert.Single(Run("WV-MORGANTOWN", 26, form: new UsStateForm { Fields = { [WvLocalTax.PriorPaymentKey] = "false" } }));
        Assert.Equal(WvLocalTax.PriorPaymentKey, Assert.Single(Tax.FormFields).Key);
    }

    [Fact]
    public void OnlyTheWorkCityChargesTheFee()
    {
        // Living in Wheeling but working in Morgantown owes Morgantown's 3.00 x 2 weeks only.
        UsTaxLine line = Assert.Single(Run("WV-MORGANTOWN", 26, home: "WV-WHEELING"));

        Assert.Equal("local:WV-MORGANTOWN", line.Code);
        Assert.Equal(6.00m, line.Employee);

        Assert.Empty(Tax.Calculate(new UsLocalTaxInput(Loaded(), new Employee(), [Area("WV-WHEELING")], [],
            1000m, 0m, 26, new DateTime(2026, 7, 15), 0m, 1000m, new UsYearToDate(), null, null)));
    }

    [Fact]
    public void EditionHoldsFourCitiesEachWithAQuarterlyCollector()
    {
        UsPayrollRateTable edition = Loaded();
        var areas = edition.LocalAreas.Where(a => a.State == "WV").ToList();

        Assert.Equal(["WV-HUNTINGTON", "WV-MORGANTOWN", "WV-PARKERSBURG", "WV-WHEELING"], areas.Select(a => a.Id));
        Assert.Equal("$2 per week", Area("WV-WHEELING").RateText);
        Assert.Equal("$2.5 per week", Area("WV-PARKERSBURG").RateText);
        UsCollector wheeling = edition.Collectors.Single(c => c.Id == "WV-WHEELING");
        Assert.Equal(UsDepositFrequency.Quarterly, Assert.Single(wheeling.Deposits).Frequency);
        Assert.Equal("lastDayOfMonthAfterQuarter", wheeling.Deposits[0].Due.Rule);
    }

    [Fact]
    public void ZipAndCensusMapsFindTheCity()
    {
        UsPayrollRateTable edition = Loaded();

        Assert.Contains("WV-HUNTINGTON", edition.Zips["25701"]);
        Assert.Contains("WV-MORGANTOWN", edition.Zips["26505"]);
        Assert.Contains("WV-PARKERSBURG", edition.Zips["26101"]);
        Assert.Contains("WV-WHEELING", edition.Zips["26003"]);
        Assert.Equal(["WV-WHEELING"], edition.Census["place:5486452"]);
    }

    [Fact]
    public void Edition2027CarriesTheSameCities()
    {
        Assert.Equal(2.00m, Area("WV-WHEELING", "2027-01").FlatAmount);
        Assert.Equal(5.00m, Area("WV-HUNTINGTON", "2027-01").FlatAmount);
    }

    [Fact]
    public void EngineChargesTheWheelingFeeNextToTheStateTax()
    {
        // Biweekly 1,000: fake West Virginia tax 3% = 30.00; Wheeling fee 2.00 x 2 weeks = 4.00 on the local line.
        UsPayrollRateTable rates = UsEngineTestData.Edition(State("WV"));
        rates.LocalAreas.AddRange(Loaded().LocalAreas.Where(a => a.State == "WV"));
        rates.Collectors.AddRange(Loaded().Collectors.Where(c => c.Id.StartsWith("WV-")));
        Employee employee = Employee("WV", us: new UsEmployee { WorkLocalAreaIds = ["WV-WHEELING"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("WV", 0.03m)), new UsLocalTaxRegistry());

        UsPayResult result = engine.Calculate(Input(employee, rates, 1000m));

        UsTaxLine fee = Assert.Single(result.Taxes, t => t.Code == "local:WV-WHEELING");
        Assert.Equal(4.00m, fee.Employee);
        Assert.Equal("local:WV-WHEELING", fee.AgencyId);
        Assert.Equal(30.00m, Assert.Single(result.Taxes, t => t.Code == "state:WV").Employee);
    }

}
