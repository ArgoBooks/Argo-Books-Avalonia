using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Local;

public class EditionLocalAreasTests
{
    private static readonly DateTime August = new(2026, 8, 14);

    private static EditionLocalAreas Areas(params UsPayrollRateTable[] editions) =>
        new(UsTestPayroll.Rates(editions.Length > 0 ? editions : [UsTestPayroll.Edition("2026-07")]), August);

    [Fact]
    public void ForZipReadsTheEditionsAreaWithItsCollectorAndRate()
    {
        UsLocalArea area = Assert.Single(Areas().ForZip("19103"));

        Assert.Equal("PA-510101", area.Id);
        Assert.Equal("PA", area.State);
        Assert.Equal("Philadelphia", area.Name);
        Assert.Equal(0.0375m, area.ResidentRate);
        Assert.Equal(0.0344m, area.NonresidentRate);
        Assert.Equal("PA-PHILA", area.CollectorId);
        Assert.Equal("Philadelphia Department of Revenue", area.CollectorName);
        Assert.Equal("3.75% resident, 3.44% non-resident", area.RateText);
        Assert.False(area.Retired);
    }

    [Fact]
    public void ForZipReadsTheFirstFiveDigitsAndListsEveryArea()
    {
        var areas = Areas();

        Assert.Equal("PA-510101", Assert.Single(areas.ForZip(" 19103-1234 ")).Id);
        Assert.Equal(["OH-18000", "OH-22694", "OH-SD-2502"], areas.ForZip("43017").Select(a => a.Id));
        Assert.Empty(areas.ForZip("75201"));
        Assert.Empty(areas.ForZip(string.Empty));
    }

    [Fact]
    public void ForZipAndForCensusLeaveOutARetiredArea()
    {
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Area("OH-22694")!.Retired = true;
        edition.Census["place:3922694"] = ["OH-22694"];
        var areas = Areas(edition);

        Assert.Equal(["OH-18000", "OH-SD-2502"], areas.ForZip("43017").Select(a => a.Id));
        Assert.Empty(areas.ForCensus(["place:3922694"]));
    }

    [Fact]
    public void ForCensusReadsTheEditionsCensusMapWithoutRepeats()
    {
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Census["unsd:3904490"] = ["OH-SD-2502", "OH-18000"];

        var found = Areas(edition).ForCensus(["place:3918000", "unsd:3904490", "county:39049"]);

        Assert.Equal(["OH-18000", "OH-SD-2502"], found.Select(a => a.Id));
        Assert.Equal("Columbus Income Tax Division", found[0].CollectorName);
    }

    [Fact]
    public void FindKeepsARetiredAreaFlaggedAndReturnsNullForAnUnknownOne()
    {
        UsPayrollRateTable edition = UsTestPayroll.Edition("2026-07");
        edition.Area("OH-22694")!.Retired = true;
        var areas = Areas(edition);

        UsLocalArea? retired = areas.Find("OH-22694");
        Assert.NotNull(retired);
        Assert.True(retired.Retired);
        Assert.Equal("Dublin", retired.Name);
        Assert.Null(areas.Find("OH-GONE"));
    }

    [Fact]
    public void StateHasLocalTaxWhenTheEditionHasAnAreaThere()
    {
        var areas = Areas();

        Assert.True(areas.StateHasLocalTax("PA"));
        Assert.True(areas.StateHasLocalTax("oh"));
        Assert.False(areas.StateHasLocalTax("TX"));
        Assert.False(areas.StateHasLocalTax(string.Empty));
    }

    [Fact]
    public void TheEditionCoveringTheDateIsRead()
    {
        UsPayrollRateTable first = UsTestPayroll.Edition("2026-01");
        UsPayrollRateTable second = UsTestPayroll.Edition("2026-07");
        first.Area("PA-510101")!.Name = "Philadelphia (first half)";
        var rates = UsTestPayroll.Rates(first, second);

        Assert.Equal("Philadelphia (first half)", new EditionLocalAreas(rates, new DateTime(2026, 6, 30)).Find("PA-510101")?.Name);
        Assert.Equal("Philadelphia", new EditionLocalAreas(rates, new DateTime(2026, 7, 1)).Find("PA-510101")?.Name);
    }

    [Fact]
    public void ADateNoEditionCoversReadsTheLatestEditionBeforeIt()
    {
        UsPayrollRateTable first = UsTestPayroll.Edition("2026-01");
        UsPayrollRateTable later = UsTestPayroll.Edition("2027-01");
        first.Area("PA-510101")!.Name = "Philadelphia (2026)";
        later.Area("PA-510101")!.Name = "Philadelphia (2027)";
        var rates = UsTestPayroll.Rates(later, first);

        var between = new EditionLocalAreas(rates, new DateTime(2026, 8, 14));
        Assert.Equal("Philadelphia (2026)", Assert.Single(between.ForZip("19103")).Name);
        Assert.Equal("Philadelphia (2026)", Assert.Single(between.ForCensus(["place:4260000"])).Name);
        Assert.True(between.StateHasLocalTax("PA"));
        Assert.Equal("Philadelphia (2027)", new EditionLocalAreas(rates, new DateTime(2027, 9, 1)).Find("PA-510101")?.Name);
    }

    [Fact]
    public void ADateBeforeEveryEditionReadsTheEarliest()
    {
        UsPayrollRateTable first = UsTestPayroll.Edition("2026-07");
        first.Area("PA-510101")!.Name = "Philadelphia (2026)";
        var rates = UsTestPayroll.Rates(UsTestPayroll.Edition("2027-01"), first);

        Assert.Equal("Philadelphia (2026)", new EditionLocalAreas(rates, new DateTime(2026, 6, 30)).Find("PA-510101")?.Name);
    }

    [Fact]
    public void WithNoEditionsAtAllNothingIsFound()
    {
        var areas = new EditionLocalAreas(UsTestPayroll.Rates(Array.Empty<UsPayrollRateTable>()), August);

        Assert.Empty(areas.ForZip("19103"));
        Assert.Empty(areas.ForCensus(["place:4260000"]));
        Assert.Null(areas.Find("PA-510101"));
        Assert.False(areas.StateHasLocalTax("PA"));
    }
}
