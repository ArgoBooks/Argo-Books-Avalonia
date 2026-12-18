using ArgoBooks.UsPayrollRates.Census;
using Xunit;

namespace ArgoBooks.Tests.Tools;

public class CensusFilesTests
{
    private static CensusFiles Open() =>
        CensusFiles.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Census"));

    [Fact]
    public void ZipMapsToPlaceSubdivisionCountyAndSchoolDistrictAndBack()
    {
        var census = Open();

        Assert.Equal(["0141968", "0146696", "0151096"], census.PlacesForZip("35004"));
        Assert.Equal(["0111592223"], census.CountySubdivisionsForZip("35004"));
        Assert.Equal(["01115"], census.CountiesForZip("35004"));
        Assert.Equal(["0100011", "0103062"], census.SchoolDistrictsForZip("35004"));

        Assert.Equal(["35004"], census.ZipsForPlace("0141968"));
        Assert.Equal(["35004"], census.ZipsForCountySubdivision("0111592223"));
        Assert.Equal(["35005", "35006"], census.ZipsForCounty("01073"));
        Assert.Equal(["35005", "35006"], census.ZipsForSchoolDistrict("0101920"));
    }

    [Fact]
    public void ZipWithNoPlaceHasNoEmptyPlaceKey()
    {
        Assert.Empty(Open().ZipsForPlace(string.Empty));
        Assert.Empty(Open().ZipsForPlace("9999999"));
    }

    [Fact]
    public void NamesComeFromGazetteersLooseOrZipped()
    {
        var census = Open();

        Assert.Equal("Leeds city", census.Name("place", "0141968"));
        Assert.Equal("Moody CCD", census.Name("cousub", "0111592223"));
        Assert.Equal("Jefferson County", census.Name("county", "01073"));
        Assert.Equal("Leeds City School District", census.Name("unsd", "0100011"));
        Assert.Null(census.Name("place", "0000000"));
        Assert.Throws<ArgumentException>(() => census.Name("nonsense", "1"));
    }

    [Fact]
    public void WrongSourcesFolderThrowsInsteadOfReturningEmptyMaps()
    {
        Assert.Throws<DirectoryNotFoundException>(() => CensusFiles.Load(Path.Combine(Path.GetTempPath(), "no-such-census-" + Guid.NewGuid().ToString("N"))));

        string empty = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var census = CensusFiles.Load(empty);
            var place = Assert.Throws<FileNotFoundException>(() => census.PlacesForZip("35004"));
            Assert.Contains("ZCTA520-place20-rel-2020.txt", place.Message);
            Assert.Throws<FileNotFoundException>(() => census.SchoolDistrictsForZip("35004"));
            Assert.Throws<FileNotFoundException>(() => census.Name("place", "0141968"));
        }
        finally
        {
            Directory.Delete(empty, true);
        }
    }
}
