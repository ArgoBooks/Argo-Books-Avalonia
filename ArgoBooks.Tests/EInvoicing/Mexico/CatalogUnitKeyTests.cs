using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Data;
using ArgoBooks.Localization;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The full c_ClaveUnidad catalogue the app ships, and the unit keys the product window offers a Mexican company.</summary>
public class CatalogUnitKeyTests
{
    [Fact]
    public void EveryUnitKeyOfTheSatWorkbookIsShippedOnce()
    {
        var keys = SatCatalogs.UnitKeys;

        Assert.Equal(2_418, keys.Count);
        Assert.Equal(keys.Count, keys.Select(k => k.Code).Distinct().Count());
        Assert.All(keys, k => Assert.False(string.IsNullOrWhiteSpace(k.Name)));
    }

    [Theory]
    [InlineData("E48", "Unidad de servicio")]
    [InlineData("H87", "Pieza")]
    [InlineData("HUR", "Hora")]
    [InlineData("ACT", "Actividad")]
    [InlineData("E51", "Trabajo")]
    [InlineData("A9", "Tarifa")]
    [InlineData("XUN", "Unidad")]
    [InlineData("MON", "Mes")]
    [InlineData("05", "Ascensor")]
    [InlineData("Ohm", "Ohm")]
    public void KnownUnitKeysCarryTheirOfficialNames(string code, string name)
    {
        Assert.Equal(name, SatCatalogs.UnitKeyName(code));
    }

    [Fact]
    public void AKeyTheWorkbookMisspellsCarriesTheSchemasSpelling()
    {
        Assert.Equal("Dina por centímetro", SatCatalogs.UnitKeyName("DX"));
        Assert.False(SatCatalogs.IsUnitKey("Dx"));
    }

    [Fact]
    public void EveryCommonUnitCodeIsASatKey()
    {
        Assert.All(UnitCodes.Common, code => Assert.True(SatCatalogs.IsUnitKey(code), code));
    }

    [Fact]
    public void MexicoIsOfferedEverySatUnitWithTheCommonOnesFirst()
    {
        var options = UnitCodeOptions.Mexico();

        Assert.Equal(SatCatalogs.UnitKeys.Count, options.Count);
        Assert.Equal(options.Count, options.Select(o => o.Code).Distinct().Count());
        Assert.Equal(UnitCodes.Common, options.Take(UnitCodes.Common.Count).Select(o => o.Code));
        Assert.Equal(UnitCodeOptions.All().Select(o => o.Label), options.Take(UnitCodes.Common.Count).Select(o => o.Label));

        var hour = options.Single(o => o.Code == "HUR");
        Assert.Equal($"HUR · {UnitCodes.Name("HUR").Translate()}", hour.Label);
        Assert.Equal("Hora", hour.OfficialName);
        Assert.Equal("ACT · Actividad", options.Single(o => o.Code == "ACT").Label);
    }
}
