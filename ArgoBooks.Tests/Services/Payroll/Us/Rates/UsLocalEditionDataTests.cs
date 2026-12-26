using ArgoBooks.Core.Models.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

/// <summary>The repo editions' ZIP and Census maps, as the local builders write them from the Census 2020 ZCTA relationship files.</summary>
public class UsLocalEditionDataTests
{
    // Kinds the employee window offers only from the state's full list: Ohio's JEDDs and JEDZs, Portland Metro, and the areas a calculator picks itself.
    private static readonly string[] ListOnlyKinds = ["jedd", "district", "special", "default", "statewide"];

    public static TheoryData<string> Editions => new() { "2026-07", "2027-01" };

    private static bool Maps(UsPayrollRateTable table, string zip, string id) =>
        table.Zips.TryGetValue(zip, out List<string>? ids) && ids.Contains(id);

    // 10550 is Mount Vernon (0.02% of it in the Bronx), 11001 Floral Park and 11040 New Hyde Park are mostly in Nassau County, 10803 is Pelham.
    [Theory]
    [MemberData(nameof(Editions))]
    public void AZipMostlyOutsideNewYorkCityDoesNotSuggestIt(string fileId)
    {
        UsPayrollRateTable table = UsTestEditions.Load(fileId);

        Assert.False(Maps(table, "10550", "NY-NYC"));
        Assert.False(Maps(table, "11001", "NY-NYC"));
        Assert.False(Maps(table, "11040", "NY-NYC"));
        Assert.False(Maps(table, "10803", "NY-NYC"));
        Assert.True(Maps(table, "10001", "NY-NYC"));
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void EveryAreaIsReachedByAZipOrCensusKeyUnlessOnlyTheFullListOffersIt(string fileId)
    {
        UsPayrollRateTable table = UsTestEditions.Load(fileId);
        var keyed = table.Zips.Values.Concat(table.Census.Values).SelectMany(ids => ids).ToHashSet();

        string[] unreached = table.LocalAreas
            .Where(a => !a.Retired && !keyed.Contains(a.Id) && !ListOnlyKinds.Contains(a.Kind))
            .Select(a => a.Id)
            .ToArray();

        Assert.Empty(unreached);
    }

    // The 2026 gazetteer renumbered both as municipalities; the 2020 ZIP file still has them as townships.
    [Theory]
    [MemberData(nameof(Editions))]
    public void APennsylvaniaMunicipalityHasZipsAndBothCensusCodes(string fileId)
    {
        UsPayrollRateTable table = UsTestEditions.Load(fileId);

        Assert.Contains("PA-731201", table.Census["cousub:4200351794"]);
        Assert.Contains("PA-731201", table.Census["cousub:4200351696"]);
        Assert.True(Maps(table, "15228", "PA-731201"));
        Assert.Contains("PA-720501", table.Census["cousub:4200359032"]);
        Assert.True(Maps(table, "15235", "PA-720501"));
    }

    [Fact]
    public void AMunicipalityInTwoCountiesIsMappedInBoth()
    {
        UsPayrollRateTable table = UsTestEditions.Load("2026-07");

        Assert.Contains("PA-170308", table.Census["cousub:4203325136"]);
        Assert.Contains("PA-170308", table.Census["cousub:4206525136"]);
    }

    [Theory]
    [MemberData(nameof(Editions))]
    public void TheCityThatHoldsMostOfAZipIsMarked(string fileId)
    {
        UsPayrollRateTable table = UsTestEditions.Load(fileId);

        Assert.Contains("PA-510101", table.ZipMajority["19103"]);
        Assert.Contains("NY-YONKERS", table.Zips["10708"]);
        Assert.False(table.ZipMajority.TryGetValue("10708", out List<string>? most) && most.Contains("NY-YONKERS"));
    }
}
