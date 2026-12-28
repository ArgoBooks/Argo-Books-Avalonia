using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Inventory;
using Xunit;

namespace ArgoBooks.Tests.Data;

public class GstUnitsTests
{
    [Fact]
    public void ListHoldsEveryCodeOnceInAlphabeticalOrder()
    {
        var codes = GstUnits.All.Select(u => u.Code).ToList();

        Assert.Equal(45, codes.Count);
        Assert.Equal(codes.Distinct().Count(), codes.Count);
        Assert.Equal(codes.Order(StringComparer.Ordinal), codes);
        Assert.All(codes, c => Assert.Matches("^[A-Z]{3}$", c));
    }

    [Fact]
    public void EveryCodeHasAPlainName()
    {
        Assert.All(GstUnits.All, u => Assert.NotEqual(u.Code, u.Name));
    }

    [Theory]
    [InlineData("NOS", "Numbers")]
    [InlineData("KGS", "Kilograms")]
    [InlineData("MTR", "Metres")]
    [InlineData("SQF", "Square feet")]
    [InlineData("SET", "Sets")]
    [InlineData("OTH", "Others")]
    public void ProductWindowNamesMatchTheDesign(string code, string name)
    {
        Assert.Equal(name, GstUnits.ByCode(code)!.Name);
    }

    [Theory]
    [InlineData("nos", "NOS")]
    [InlineData(" Kgs ", "KGS")]
    public void CodesAreFoundInAnyCase(string typed, string code)
    {
        Assert.Equal(code, GstUnits.ByCode(typed)?.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("XYZ")]
    [InlineData("NA")]
    public void UnknownCodesFindNothing(string? typed)
    {
        Assert.Null(GstUnits.ByCode(typed));
    }

    [Theory]
    [InlineData("Each", "NOS")]
    [InlineData("kg", "KGS")]
    [InlineData("g", "GMS")]
    [InlineData("L", "LTR")]
    [InlineData("mL", "MLT")]
    [InlineData("gal", "UGS")]
    [InlineData("m", "MTR")]
    [InlineData("cm", "CMS")]
    [InlineData("Box", "BOX")]
    [InlineData("Pack", "PAC")]
    [InlineData("lb", "OTH")]
    [InlineData("oz", "OTH")]
    [InlineData("ft", "OTH")]
    [InlineData("hr", "OTH")]
    [InlineData("day", "OTH")]
    [InlineData(null, "NOS")]
    [InlineData("SQF", "SQF")]
    public void StockUnitsMapToGstCodes(string? unit, string code)
    {
        Assert.Equal(code, GstUnits.ForStockUnit(unit));
    }

    [Fact]
    public void EveryStockUnitMapsToACodeOnTheList()
    {
        Assert.All(StockUnits.All, u => Assert.NotNull(GstUnits.ByCode(GstUnits.ForStockUnit(u))));
    }
}
