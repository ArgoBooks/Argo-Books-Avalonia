using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class OhLocalTaxTests
{
    private static readonly OhLocalTax Tax = new();

    private static UsPayrollRateTable Edition(string fileId = "2026-07") => UsTestEditions.Load(fileId);

    private static UsLocalAreaRates Area(string id, string fileId = "2026-07") =>
        Edition(fileId).Area(id) ?? throw new InvalidOperationException($"{id} is not in {fileId}.");

    private static IReadOnlyList<UsTaxLine> Run(string[] home, string[] work, decimal wages, decimal supplemental = 0m,
        string fileId = "2026-07", UsStateForm? form = null, DateTime? payDate = null) =>
        Tax.Calculate(new UsLocalTaxInput(Edition(fileId), UsEngineTestData.Employee("OH"),
            home.Select(id => Area(id, fileId)).ToList(), work.Select(id => Area(id, fileId)).ToList(),
            wages, supplemental, 26, payDate ?? PayDate, 0m, wages + supplemental, new UsYearToDate(), form, null));

    private static UsStateForm Exemptions(int count) => new() { Fields = { ["exemptions"] = count.ToString() } };

    private static UsTaxLine Line(IReadOnlyList<UsTaxLine> lines, string areaId) =>
        Assert.Single(lines, l => l.Code == $"local:{areaId}");

    [Fact]
    public void TheWorkCityTaxesTheWages()
    {
        // Columbus 2.5% (The Finder, municipal rate table) x 2,000.00 = 50.00.
        var lines = Run([], ["OH-18000"], 2000m);

        Assert.Equal(50.00m, Line(lines, "OH-18000").Employee);
        Assert.Equal(2000m, Line(lines, "OH-18000").TaxableWages);
    }

    [Fact]
    public void BonusPayIsTaxedWithTheWages()
    {
        // 1,800.00 + 200.00 bonus at 2.5% = 50.00.
        Assert.Equal(50.00m, Line(Run([], ["OH-18000"], 1800m, 200m), "OH-18000").Employee);
    }

    [Fact]
    public void ACityWithNoCreditStillTaxesAResidentOfAnotherCity()
    {
        // Work in Cleveland 2.5%: 50.00. Home Elida 0.75% with a 0% credit (CCA tax rates): 2,000 x 0.75% = 15.00 owed on top.
        var lines = Run(["OH-24808"], ["OH-16000"], 2000m);

        Assert.Equal(50.00m, Line(lines, "OH-16000").Employee);
        Assert.Equal(15.00m, Line(lines, "OH-24808").Employee);
    }

    [Fact]
    public void TheCreditLimitCapsTheHomeCityCredit()
    {
        // Home Burton 1.0%, credit 50% limit 0.50% (CCA): work tax 50.00 x 50% = 25.00, but the limit is 2,000 x 0.5% = 10.00. 20.00 - 10.00 = 10.00.
        var lines = Run(["OH-10436"], ["OH-16000"], 2000m);

        Assert.Equal(10.00m, Line(lines, "OH-10436").Employee);
    }

    [Fact]
    public void AFullCreditHomeCityCappedByItsLimit()
    {
        // Home Avon 1.95%, credit 100% limit 1.70% (RITA): credit min(50.00, 34.00) = 34.00, so 39.00 - 34.00 = 5.00.
        var lines = Run(["OH-03352"], ["OH-01000"], 2000m);

        Assert.Equal(5.00m, Line(lines, "OH-03352").Employee);
    }

    [Fact]
    public void APartialCreditHomeCityCapsTheCreditAtFactorTimesItsCreditRate()
    {
        // Home Germantown 1.5%, RITA credit 60% of up to 1.5% (CCA lists 60% / 0.90%): credit min(50.00 x 60%, 2,000 x 0.9%) = 18.00, so 30.00 - 18.00 = 12.00.
        Assert.Equal(12.00m, Line(Run(["OH-29932"], ["OH-21000"], 2000m), "OH-29932").Employee);

        // Home Cleveland Heights 2.25%, RITA credit 50% of up to 1%: credit min(25.00, 10.00) = 10.00, so 45.00 - 10.00 = 35.00.
        Assert.Equal(35.00m, Line(Run(["OH-16014"], ["OH-16000"], 2000m), "OH-16014").Employee);

        // Home Bratenahl 2%, RITA credit 50% of up to 2%: credit min(25.00, 20.00) = 20.00, so 40.00 - 20.00 = 20.00.
        Assert.Equal(20.00m, Line(Run(["OH-08336"], ["OH-16000"], 2000m), "OH-08336").Employee);
    }

    [Fact]
    public void WorkAndHomeInTheSameCityIsOneLine()
    {
        var lines = Run(["OH-16000"], ["OH-16000"], 2000m);

        Assert.Equal(50.00m, Line(lines, "OH-16000").Employee);
        Assert.Single(lines);
    }

    [Fact]
    public void ACreditThatCoversTheHomeTaxLeavesNoHomeLine()
    {
        // Home Cleveland 2.5%, credit 100% limit 2.50% (CCA): work Columbus 50.00 covers the 50.00 home tax.
        var lines = Run(["OH-16000"], ["OH-18000"], 2000m);

        Assert.Equal(50.00m, Line(lines, "OH-18000").Employee);
        Assert.Single(lines);
    }

    [Fact]
    public void WithNoWorkCityTheHomeCityTaxesTheWages()
    {
        // CCA withholding form line 5: tax from work in a non-taxing area goes to the city of residence. Burton 1.0% x 2,000 = 20.00.
        Assert.Equal(20.00m, Line(Run(["OH-10436"], [], 2000m), "OH-10436").Employee);
    }

    [Fact]
    public void ACollectorIsNamedOnEachLine()
    {
        var lines = Run([], ["OH-16000"], 2000m);

        Assert.Equal("local:OH-CCA", Line(lines, "OH-16000").AgencyId);
        Assert.Equal("Central Collection Agency (CCA)", Line(lines, "OH-16000").AgencyName);
    }

    [Fact]
    public void ATraditionalSchoolDistrictTaxesWagesAfterExemptions()
    {
        // Bluffton EVSD 0.50% traditional: 2,000 - 650 x 2 / 26 (50.00) = 1,950 x 0.5% = 9.75.
        var lines = Run(["OH-0203"], [], 2000m, form: Exemptions(2));

        Assert.Equal(9.75m, Line(lines, "OH-0203").Employee);
        Assert.Equal(1950m, Line(lines, "OH-0203").TaxableWages);
    }

    [Fact]
    public void ATraditionalDistrictWithNoExemptionsTaxesAllWages()
    {
        Assert.Equal(10.00m, Line(Run(["OH-0203"], [], 2000m), "OH-0203").Employee);
    }

    [Theory]
    [InlineData("OH", false)]
    [InlineData("IN", true)]
    public void ABlankExemptionCountUsesTheIt4(string workState, bool onHomeForm)
    {
        // IT 4: 1 + 1 + 1 = 3 exemptions. Bluffton EVSD 0.50% traditional: 2,000 - 650 x 3 / 26 (75.00) = 1,925 x 0.5% = 9.63.
        var it4 = new UsStateForm { Fields = { ["yourExemption"] = "1", ["spouseExemption"] = "1", ["dependents"] = "1" } };
        var us = new UsEmployee { StateForm = onHomeForm ? new UsStateForm() : it4, HomeStateForm = onHomeForm ? it4 : null };
        UsPayrollRateTable rates = Edition();
        IReadOnlyList<UsTaxLine> lines = Tax.Calculate(new UsLocalTaxInput(rates, UsEngineTestData.Employee(workState, "OH", us),
            [Area("OH-0203")], [], 2000m, 0m, 26, PayDate, 0m, 2000m, new UsYearToDate(), new UsStateForm(), null));

        Assert.Equal(9.63m, Line(lines, "OH-0203").Employee);
    }

    [Fact]
    public void AnEarnedIncomeDistrictIgnoresExemptions()
    {
        // Trimble LSD 1.00% earned income: 2,000 x 1% = 20.00 whatever the exemptions.
        Assert.Equal(20.00m, Line(Run(["OH-0505"], [], 2000m, form: Exemptions(3)), "OH-0505").Employee);
    }

    [Fact]
    public void ExemptionsCannotTakeTheDistrictBaseBelowZero()
    {
        Assert.Empty(Run(["OH-0203"], [], 40m, form: Exemptions(2)));
    }

    [Fact]
    public void SchoolDistrictRatesFollowTheEdition()
    {
        // Pike-Delta-York traditional: 1.00% in 2026, 1.25% from 2027 (The Finder, school district rate table).
        Assert.Equal(20.00m, Line(Run(["OH-2605"], [], 2000m), "OH-2605").Employee);
        Assert.Equal(25.00m, Line(Run(["OH-2605"], [], 2000m, fileId: "2027-01", payDate: new DateTime(2027, 1, 15)), "OH-2605").Employee);
    }

    [Fact]
    public void AWorkCityAndAHomeDistrictBothApply()
    {
        var lines = Run(["OH-0505"], ["OH-18000"], 2000m);

        Assert.Equal(50.00m, Line(lines, "OH-18000").Employee);
        Assert.Equal(20.00m, Line(lines, "OH-0505").Employee);
    }

    [Fact]
    public void NothingIsChargedWhenNoAreaIsChosen()
    {
        Assert.Empty(Run([], [], 2000m));
    }

    [Fact]
    public void TheEngineChargesTheWorkCity()
    {
        UsPayrollRateTable source = Edition();
        UsPayrollRateTable rates = Edition2();
        rates.LocalAreas.AddRange(source.LocalAreas);
        rates.Collectors.AddRange(source.Collectors);
        Employee employee = UsEngineTestData.Employee("OH", us: new UsEmployee { WorkLocalAreaIds = ["OH-16000"], HomeLocalAreaIds = ["OH-0505"] });
        var engine = new UsPayrollEngine(new FakeStates(new FakeStateWithholding("OH", 0m)), new FakeLocals(Tax));

        UsPayResult result = engine.Calculate(Input(employee, rates, 2000m));

        Assert.Equal(50.00m, Assert.Single(result.Taxes, t => t.Code == "local:OH-16000").Employee);
        Assert.Equal(20.00m, Assert.Single(result.Taxes, t => t.Code == "local:OH-0505").Employee);
        Assert.Equal("local:OH-CCA", Assert.Single(result.Taxes, t => t.Code == "local:OH-16000").AgencyId);
    }

    private static UsPayrollRateTable Edition2() => UsEngineTestData.Edition(UsEngineTestData.State("OH"));

    [Fact]
    public void AZipAndCensusLookupFindTheAreas()
    {
        UsPayrollRateTable table = Edition();

        // ZCTA 44113 overlaps Cleveland city (place 3916000) in the Census relationship file.
        Assert.Contains("OH-16000", table.Zips["44113"]);
        Assert.Contains("OH-16000", table.Census["place:3916000"]);
        // Bluffton Exempted Village School District is unified district 3904521 in the Census gazetteer.
        Assert.Contains("OH-0203", table.Census["unsd:3904521"]);
    }

    [Fact]
    public void EveryAreaHasACollectorAndOnlyOhioAreasAreHere()
    {
        UsPayrollRateTable table = Edition();
        var ohio = table.LocalAreas.Where(a => a.State == "OH").ToList();

        Assert.NotEmpty(ohio);
        Assert.All(ohio, a => Assert.Contains(table.Collectors, c => c.Id == a.CollectorId && c.Deposits.Count > 0 && c.Name.Length > 0));
        Assert.All(ohio, a => Assert.False(string.IsNullOrWhiteSpace(a.RateText)));
    }

    [Fact]
    public void ZeroRateCitiesAreNotOffered()
    {
        Assert.DoesNotContain(Edition().LocalAreas, a => a.State == "OH" && a.ResidentRate == 0m);
    }

    [Fact]
    public void TheFormAsksForExemptions()
    {
        Assert.Equal("exemptions", Assert.Single(Tax.FormFields).Key);
    }
}
