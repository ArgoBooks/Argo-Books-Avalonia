using System.Diagnostics;
using System.IO.Compression;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using Xunit.Abstractions;

namespace ArgoBooks.Tests.Services.SalesTax;

public class HsnCatalogTests(ITestOutputHelper output)
{
    private static HsnCatalog BuiltIn => HsnCatalog.BuiltIn;

    private static List<string> Codes(IEnumerable<HsnCode> codes) => codes.Select(c => c.Code).ToList();

    #region The built-in list

    [Fact]
    public void BuiltInListReadsWithoutSkippingAnything()
    {
        Assert.NotEmpty(BuiltIn.All);
        Assert.Empty(BuiltIn.Skipped);
    }

    [Theory]
    [InlineData("9401", HsnKind.Goods)]
    [InlineData("9403", HsnKind.Goods)]
    [InlineData("9405", HsnKind.Goods)]
    [InlineData("6303", HsnKind.Goods)]
    [InlineData("9987", HsnKind.Services)]
    public void SampleCompanyCodesAreOnTheList(string code, HsnKind kind)
    {
        Assert.Equal(kind, BuiltIn.Find(code)!.Kind);
    }

    [Theory]
    [InlineData("9401", "Seats (other than those of heading 9402), whether or not convertible into beds, and parts thereof")]
    [InlineData("9403", "Other furniture and parts thereof")]
    [InlineData("9987", "Maintenance, repair and installation (except construction) services")]
    [InlineData("997212", "Rental or leasing services involving own or leased non-residential property")]
    public void DescriptionsAreTheOfficialText(string code, string description)
    {
        Assert.Equal(description, BuiltIn.Find(code)!.Description);
    }

    [Theory]
    [InlineData("9401", "Seats")]
    [InlineData("9403", "Other furniture")]
    [InlineData("9405", "Lamps and lighting fittings")]
    [InlineData("6303", "Curtains and interior blinds")]
    [InlineData("9987", "Maintenance and installation")]
    public void ReturnDescriptionsMatchTheGstr1HsnSummary(string code, string description)
    {
        Assert.Equal(description, BuiltIn.Find(code)!.ReturnDescription);
    }

    [Fact]
    public void EveryReturnDescriptionFitsThirtyCharacters()
    {
        Assert.All(BuiltIn.All, c => Assert.InRange(c.ReturnDescription.Length, 1, HsnCatalog.ReturnDescriptionLength));
    }

    [Fact]
    public void EveryCodeHasFourToEightDigits()
    {
        Assert.All(BuiltIn.All, c => Assert.Matches("^[0-9]{4,8}$", c.Code));
    }

    #endregion

    #region The full list

    [Fact]
    public void TheListHoldsEveryTariffItemSubheadingHeadingAndSacCode()
    {
        var goods = BuiltIn.All.Where(c => c.Kind == HsnKind.Goods).ToList();
        var services = BuiltIn.All.Where(c => c.Kind == HsnKind.Services).ToList();

        Assert.InRange(goods.Count(c => c.Code.Length == 8), 12_000, 13_500);
        Assert.InRange(goods.Count(c => c.Code.Length == 6), 5_400, 5_900);
        Assert.InRange(goods.Count(c => c.Code.Length == 4), 1_200, 1_260);
        Assert.InRange(services.Count(c => c.Code.Length == 6), 550, 600);
        Assert.InRange(services.Count(c => c.Code.Length == 4), 28, 35);
    }

    [Fact]
    public void EveryCodeSitsUnderTheCodeTwoDigitsShorter()
    {
        Assert.All(BuiltIn.All.Where(c => c.Code.Length > 4), c => Assert.NotNull(BuiltIn.Find(c.Code[..^2])));
    }

    [Theory]
    [InlineData("94016100", "Other seats, with wooden frames: upholstered")]
    [InlineData("85171300", "Telephone sets, including smartphones and other telephones for cellular networks or for other wireless networks: smartphones")]
    [InlineData("998212", "Legal advisory and representation services concerning other fields of law")]
    public void TariffItemsReadWithTheLinesTheyAreNestedUnder(string code, string description)
    {
        Assert.Equal(description, BuiltIn.Find(code)!.Description);
    }

    [Theory]
    [InlineData("29183060")]
    [InlineData("29183070")]
    [InlineData("71081310")]
    public void TariffItemsAddedByTheFinanceActsAreOnTheList(string code)
    {
        Assert.Equal(HsnCodeCheck.Ok, BuiltIn.Check(code, HsnKind.Goods, 6));
    }

    [Fact]
    public void TheFullListLoadsAndSearchesFastEnoughToSearchAsYouType()
    {
        var load = Stopwatch.StartNew();
        var catalog = LoadBuiltInAgain();
        load.Stop();

        string[] typed = ["c", "ch", "cha", "chai", "chair", "cotton shirt", "mobile phone", "rice", "9403", "repair"];
        catalog.Search("warm up", HsnKind.Goods);
        var search = Stopwatch.StartNew();
        foreach (var text in typed)
            catalog.Search(text, HsnKind.Goods);
        search.Stop();
        var perSearch = search.Elapsed.TotalMilliseconds / typed.Length;

        output.WriteLine($"Loaded {catalog.All.Count} codes in {load.ElapsedMilliseconds} ms; a search takes {perSearch:F1} ms.");
        Assert.InRange(load.ElapsedMilliseconds, 0, 5_000);
        Assert.InRange(perSearch, 0, 250);
    }

    private static HsnCatalog LoadBuiltInAgain()
    {
        var assembly = typeof(HsnCatalog).Assembly;
        var names = assembly.GetManifestResourceNames();
        using var codes = new StreamReader(new GZipStream(
            assembly.GetManifestResourceStream(names.Single(n => n.EndsWith(".hsn-sac.tsv.gz", StringComparison.Ordinal)))!,
            CompressionMode.Decompress));
        using var words = new StreamReader(assembly.GetManifestResourceStream(names.Single(n => n.EndsWith(".hsn-words.tsv", StringComparison.Ordinal)))!);
        return HsnCatalog.Parse(codes, words);
    }

    #endregion

    #region Search

    [Theory]
    [InlineData("chair")]
    [InlineData("Chairs")]
    [InlineData("940")]
    [InlineData("9401")]
    [InlineData("sofa")]
    public void TypingAWordOrDigitsFinds9401First(string text)
    {
        Assert.Equal("9401", BuiltIn.Search(text, HsnKind.Goods).First().Code);
    }

    [Fact]
    public void DigitsListEveryCodeStartingWithThem()
    {
        Assert.Equal(["9401", "9402", "9403", "9404", "9405", "9406"], Codes(BuiltIn.Search("940", HsnKind.Goods)).Take(6));
    }

    [Theory]
    [InlineData("table", "9403")]
    [InlineData("almirah", "9403")]
    [InlineData("mattress", "9404")]
    [InlineData("lamp", "9405")]
    [InlineData("curtain", "6303")]
    [InlineData("bed linen", "6302")]
    [InlineData("atta", "1101")]
    [InlineData("dal", "0713")]
    [InlineData("paneer", "0406")]
    [InlineData("plywood", "4412")]
    public void EverydayWordsFindTheirCode(string text, string code)
    {
        Assert.Equal(code, BuiltIn.Search(text, HsnKind.Goods).First().Code);
    }

    [Theory]
    [InlineData("repair", "9987")]
    [InlineData("installation", "9987")]
    [InlineData("shop rent", "997212")]
    [InlineData("lawyer", "998212")]
    [InlineData("interior design", "998391")]
    [InlineData("carpenter", "995476")]
    public void ServicesSearchFindsSacCodes(string text, string code)
    {
        Assert.Equal(code, BuiltIn.Search(text, HsnKind.Services).First().Code);
    }

    [Fact]
    public void GoodsAndServicesNeverMix()
    {
        Assert.DoesNotContain(BuiltIn.Search("99", HsnKind.Goods), c => c.Kind == HsnKind.Services);
        Assert.DoesNotContain(BuiltIn.Search("installation", HsnKind.Goods), c => c.Code == "9987");
        Assert.All(BuiltIn.Search("repair", HsnKind.Services), c => Assert.Equal(HsnKind.Services, c.Kind));
    }

    [Fact]
    public void SixDigitsOffersOnlySubheadingsWhichKeepTheirHeadingsWords()
    {
        var found = BuiltIn.Search("chair", HsnKind.Goods, minimumDigits: 6);

        Assert.NotEmpty(found);
        Assert.All(found, c => Assert.True(c.Code.Length >= 6, c.Code));
        Assert.Contains(found, c => c.Code == "940161");
    }

    [Theory]
    [InlineData("9401.61")]
    [InlineData("9401 61")]
    public void CodesTypedWithDotsOrSpacesStillFind(string text)
    {
        Assert.Equal("940161", BuiltIn.Search(text, HsnKind.Goods).First().Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("zzqx")]
    [InlineData("12345678")]
    public void NothingToFindGivesNoCodes(string? text)
    {
        Assert.Empty(BuiltIn.Search(text, HsnKind.Goods));
    }

    [Fact]
    public void SearchStopsAtTheLimit()
    {
        Assert.Equal(3, BuiltIn.Search("9", HsnKind.Goods, limit: 3).Count);
    }

    #endregion

    #region Checking a product's code

    [Theory]
    [InlineData(null, HsnKind.Goods, 4, HsnCodeCheck.Missing)]
    [InlineData(" ", HsnKind.Goods, 4, HsnCodeCheck.Missing)]
    [InlineData("9401", HsnKind.Goods, 4, HsnCodeCheck.Ok)]
    [InlineData("940161", HsnKind.Goods, 4, HsnCodeCheck.Ok)]
    [InlineData("9401", HsnKind.Goods, 6, HsnCodeCheck.TooFewDigits)]
    [InlineData("940161", HsnKind.Goods, 6, HsnCodeCheck.Ok)]
    [InlineData("94016100", HsnKind.Goods, 6, HsnCodeCheck.Ok)]
    [InlineData("9401.61.00", HsnKind.Goods, 4, HsnCodeCheck.Ok)]
    [InlineData("998212", HsnKind.Services, 6, HsnCodeCheck.Ok)]
    [InlineData("94016199", HsnKind.Goods, 4, HsnCodeCheck.NotInList)]
    [InlineData("9987", HsnKind.Goods, 4, HsnCodeCheck.WrongKind)]
    [InlineData("9401", HsnKind.Services, 4, HsnCodeCheck.WrongKind)]
    [InlineData("1234", HsnKind.Goods, 4, HsnCodeCheck.NotInList)]
    [InlineData("94O1", HsnKind.Goods, 4, HsnCodeCheck.NotInList)]
    public void ChecksAProductsCode(string? code, HsnKind kind, int minimumDigits, HsnCodeCheck expected)
    {
        Assert.Equal(expected, BuiltIn.Check(code, kind, minimumDigits));
    }

    [Theory]
    [InlineData(2_40_00_000, 4)]
    [InlineData(5_00_00_000, 4)]
    [InlineData(5_00_00_001, 6)]
    [InlineData(0, 4)]
    public void TurnoverOverFiveCroreNeedsSixDigits(long turnoverLastYear, int digits)
    {
        Assert.Equal(digits, HsnCatalog.RequiredDigits(turnoverLastYear));
    }

    #endregion

    #region The file format

    [Fact]
    public void ReadsCodesAndSkipsNotesAndBlankLines()
    {
        var catalog = Parse("# A note\n\n9401\tSeats\r\n9403\tOther furniture\n");

        Assert.Equal(["9401", "9403"], Codes(catalog.All));
        Assert.Empty(catalog.Skipped);
    }

    [Fact]
    public void LinesThatAreNotACodeAreSkippedAndReported()
    {
        var catalog = Parse("9401\tSeats\n94X1\tBad\n940\tToo short\n940161001\tToo long\n9402\n9401\tSeats again\n");

        Assert.Equal(["9401"], Codes(catalog.All));
        Assert.Equal(5, catalog.Skipped.Count);
    }

    [Fact]
    public void CodesWithDotsOrSpacesAreStoredAsDigits()
    {
        Assert.NotNull(Parse("9401.61.00\tUpholstered\n").Find("94016100"));
    }

    [Fact]
    public void WordsFileAddsShortNamesAndSearchWords()
    {
        var catalog = Parse("9401\tSeats (other than those of heading 9402)\n940161\tOther seats, with wooden frames: upholstered\n",
            "9401\tSeats\tChair, Sofa\n");
        var seats = catalog.Find("9401")!;

        Assert.Equal("Seats", seats.ShortName);
        Assert.Equal(["chair", "sofa"], seats.Words);
        Assert.Equal("940161", catalog.Search("sofa", HsnKind.Goods, minimumDigits: 6).Single().Code);
    }

    [Fact]
    public void WordsForACodeNotOnTheListAreReported()
    {
        var catalog = Parse("9401\tSeats\n", "9999\tNothing\tnothing\n");

        Assert.Single(catalog.Skipped);
    }

    [Fact]
    public void ALongShortNameIsCutToThirtyCharacters()
    {
        var catalog = Parse("9401\tSeats\n", "9401\tSeats and chairs and sofas and stools\t\n");

        Assert.Equal("Seats and chairs and sofas and", catalog.Find("9401")!.ShortName);
    }

    [Theory]
    [InlineData("Other furniture", "Other furniture")]
    [InlineData("Other furniture and parts thereof", "Other furniture and parts")]
    [InlineData("Woven fabrics of cotton, containing 85% or more", "Woven fabrics of cotton")]
    [InlineData("Seats (other than those of heading 9402), whether or not", "Seats (other than those of")]
    [InlineData("Abcdefghijabcdefghijabcdefghijabcdefghij", "Abcdefghijabcdefghijabcdefghij")]
    public void DescriptionsAreCutAtAWordForReturns(string description, string cut)
    {
        Assert.Equal(cut, HsnCatalog.CutForReturn(description));
    }

    private static HsnCatalog Parse(string codes, string? words = null) =>
        HsnCatalog.Parse(new StringReader(codes), words == null ? null : new StringReader(words));

    #endregion
}
