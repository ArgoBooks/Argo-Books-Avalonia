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

    // ZCTA5 35005 is 82,225,453 m² of land, of which West Jefferson town holds 1,563 m²; 35006 is 269,339,993 m², of which Hueytown holds 14,682 m².
    [Fact]
    public void ASliverOfAZipIsNotMatchedToThePlaceOrBack()
    {
        var census = Open();

        Assert.Empty(census.ZipsForPlace("0181336"));
        Assert.Empty(census.ZipsForPlace("0136448"));
        Assert.DoesNotContain("0181336", census.PlacesForZip("35005"));
        Assert.DoesNotContain("0136448", census.PlacesForZip("35006"));
    }

    // North Johns town is 427,122 m², all of it inside 35006, so it keeps the ZIP though it is under 1% of the ZIP.
    [Fact]
    public void ATownWhollyInsideALargeZipKeepsIt() =>
        Assert.Equal(["35006"], Open().ZipsForPlace("0155152"));

    [Theory]
    [InlineData("county", "01115", "35004", true)]
    [InlineData("place", "0151096", "35004", true)]
    [InlineData("place", "0141968", "35004", false)]
    [InlineData("county", "01073", "35006", true)]
    [InlineData("county", "01125", "35006", false)]
    [InlineData("cousub", "0107392385", "35006", true)]
    [InlineData("unsd", "0101920", "35005", true)]
    [InlineData("unsd", "0100011", "35004", false)]
    public void CoversMostOfIsTrueOnlyForMoreThanHalfTheZipsLand(string kind, string geoid, string zip, bool most) =>
        Assert.Equal(most, Open().CoversMostOf(kind, geoid, zip));

    [Fact]
    public void ARelationshipFileWithoutItsColumnsThrows()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "ZCTA520-place20-rel-2020.txt"), "GEOID_ZCTA5_20|NAMELSAD_PLACE_20\n35004|Leeds city\n");
            var census = CensusFiles.Load(folder);

            var ex = Assert.Throws<InvalidDataException>(() => census.PlacesForZip("35004"));
            Assert.Contains("GEOID_PLACE_20", ex.Message);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void AGazetteerWithoutAGeoidColumnThrows()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "gaz-unzipped"));
            File.WriteAllText(Path.Combine(folder, "gaz-unzipped", "2026_Gaz_place_national.txt"), "USPS|NAME\nAL|Leeds city\n");
            var census = CensusFiles.Load(folder);

            var ex = Assert.Throws<InvalidDataException>(() => census.Name("place", "0141968"));
            Assert.Contains("GEOID", ex.Message);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void RelationNamesComeFromThe2020File()
    {
        var census = Open();

        Assert.Equal("North Johns CCD", census.RelationNames("cousub")["0107392385"]);
        Assert.Equal("Leeds city", census.RelationNames("place")["0141968"]);
    }

    [Fact]
    public void NamesListsTheWholeGazetteer() =>
        Assert.Equal("Leeds city", Open().Names("place")["0141968"]);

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
