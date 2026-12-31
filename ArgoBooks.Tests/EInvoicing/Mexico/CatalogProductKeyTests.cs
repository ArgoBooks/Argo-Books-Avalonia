using System.Diagnostics;
using ArgoBooks.Core.EInvoicing.Mexican;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The full c_ClaveProdServ catalogue the app ships, and the search the product window's SAT key picker runs on it.</summary>
public class CatalogProductKeyTests
{
    [Fact]
    public void EveryKeyOfTheSatWorkbookIsShippedOnce()
    {
        var keys = SatCatalogs.ProductKeys;

        Assert.Equal(52_513, keys.Count);
        Assert.All(keys, k => Assert.Matches("^[0-9]{8}$", k.Code));
        Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k.Name)));
        Assert.Equal(keys.Count, keys.Select(k => k.Code).Distinct().Count());
        Assert.Equal("01010101", keys[0].Code);
        Assert.Equal("95141904", keys[^1].Code);
    }

    [Theory]
    [InlineData("01010101", "No existe en el catálogo")]
    [InlineData("10101500", "Animales vivos de granja")]
    [InlineData("43211503", "Computadores notebook")]
    [InlineData("50181901", "Pan fresco")]
    [InlineData("80101507", "Servicios de asesoramiento sobre tecnologías de la información")]
    [InlineData("81111500", "Ingeniería de software o hardware")]
    [InlineData("81112501", "Servicio de licencias del software del computador")]
    [InlineData("84111504", "Servicios de teneduría de libros")]
    [InlineData("84111506", "Servicios de facturación")]
    [InlineData("95141904", "Unidades quirúrgicas")]
    public void KnownKeysCarryTheirOfficialNames(string code, string name)
    {
        Assert.Equal(name, SatCatalogs.ProductKeyName(code));
        Assert.True(SatCatalogs.IsProductKey(code));
    }

    [Fact]
    public void AKeyIsFoundWithSpacesAroundItButNotWhenTheSatDoesNotPublishIt()
    {
        Assert.Equal("Servicios contables", SatCatalogs.FindProductKey(" 84111500 ")?.Name);
        Assert.Null(SatCatalogs.FindProductKey("99999999"));
        Assert.Null(SatCatalogs.FindProductKey("8411150"));
        Assert.Null(SatCatalogs.FindProductKey(null));
        Assert.False(SatCatalogs.IsProductKey(""));
    }

    [Fact]
    public void TheCommonKeysAreAllInTheCatalogue()
    {
        Assert.Equal(SatCatalogs.NotInCatalogue, SatCatalogs.CommonProductKeys[0]);
        Assert.All(SatCatalogs.CommonProductKeys, code => Assert.True(SatCatalogs.IsProductKey(code), code));
        Assert.Equal(SatCatalogs.CommonProductKeys.Count, SatCatalogs.CommonProductKeys.Distinct().Count());
    }

    [Fact]
    public void DigitsListTheKeysStartingWithThem()
    {
        var found = SatCatalogs.SearchProductKeys("8111");

        Assert.Equal(50, found.Count);
        Assert.All(found, k => Assert.StartsWith("8111", k.Code));
        Assert.Equal("81111500", found[0].Code);
        Assert.Equal("81111500", SatCatalogs.SearchProductKeys("8111 1500")[0].Code);
        Assert.Equal("84111506", Assert.Single(SatCatalogs.SearchProductKeys("84111506")).Code);
        Assert.Empty(SatCatalogs.SearchProductKeys("99999"));
    }

    [Fact]
    public void WordsFindTheKeysWhoseNameHoldsThemAll()
    {
        Assert.Equal("81111500", SatCatalogs.SearchProductKeys("ingenieria de software")[0].Code);
        Assert.Equal("84111500", SatCatalogs.SearchProductKeys("servicios contables")[0].Code);

        var software = SatCatalogs.SearchProductKeys("software");
        Assert.Equal(50, software.Count);
        Assert.All(software, k => Assert.Contains("software", k.Name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(software.Count, software.Distinct().Count());
    }

    [Fact]
    public void AccentsCapitalsAndPluralsDoNotMatter()
    {
        Assert.Equal("84111506", Assert.Single(SatCatalogs.SearchProductKeys("facturacion")).Code);
        Assert.Equal("84111506", Assert.Single(SatCatalogs.SearchProductKeys("FACTURACIÓN")).Code);
        Assert.Equal(SatCatalogs.SearchProductKeys("café")[0], SatCatalogs.SearchProductKeys("cafe")[0]);
        Assert.Equal("50201706", SatCatalogs.SearchProductKeys("cafe")[0].Code);
        Assert.Contains(SatCatalogs.SearchProductKeys("computadoras"), k => k.Code == "43211503");
    }

    [Fact]
    public void TheSatsSimilarWordsAreSearchedToo()
    {
        Assert.Equal("43211508", Assert.Single(SatCatalogs.SearchProductKeys("laptop")).Code);
        Assert.Contains(SatCatalogs.SearchProductKeys("tacos"), k => k.Code == "90101504");
    }

    [Fact]
    public void AWordIsMatchedWholeOrFromItsStartNeverFromItsMiddle()
    {
        var bread = SatCatalogs.SearchProductKeys("pan");

        Assert.Equal("50181901", bread[0].Code);
        Assert.DoesNotContain(bread, k => k.Name.Contains("empanad", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" . ")]
    public void NothingTypedFindsNothing(string? text)
    {
        Assert.Empty(SatCatalogs.SearchProductKeys(text));
    }

    [Fact]
    public void SearchingTheWholeCatalogueIsQuick()
    {
        SatCatalogs.SearchProductKeys("software");
        string[] typed = ["software", "servicios de consultoria", "8111", "pan", "computadora portatil", "renta de oficina", "cafe", "licencia", "4321", "mantenimiento de equipo"];

        var clock = Stopwatch.StartNew();
        for (var round = 0; round < 2; round++)
            foreach (var text in typed)
                Assert.NotEmpty(SatCatalogs.SearchProductKeys(text));
        clock.Stop();

        Assert.True(clock.ElapsedMilliseconds < 3000, $"20 searches took {clock.ElapsedMilliseconds} ms");
    }
}
