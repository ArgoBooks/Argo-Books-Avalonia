using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.Models.Inventory;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>Each line of an e-invoice names its unit with a UN/ECE Recommendation 20 code.</summary>
public class UnitCodeTests
{
    [Theory]
    [InlineData("Each", "C62")]
    [InlineData("kg", "KGM")]
    [InlineData("g", "GRM")]
    [InlineData("lb", "LBR")]
    [InlineData("oz", "ONZ")]
    [InlineData("L", "LTR")]
    [InlineData("mL", "MLT")]
    [InlineData("gal", "GLL")]
    [InlineData("m", "MTR")]
    [InlineData("cm", "CMT")]
    [InlineData("ft", "FOT")]
    [InlineData("Box", "XBX")]
    [InlineData("Pack", "XPK")]
    [InlineData("hr", "HUR")]
    [InlineData("day", "DAY")]
    public void BuiltInUnit_HasItsOwnCode(string unit, string code)
    {
        Assert.Equal(code, UnitCodes.For(unit, null));
        Assert.Equal(code, UnitCodes.For(unit, "XBO"));
        Assert.False(UnitCodes.NeedsPicking(unit));
    }

    [Fact]
    public void EveryStockUnit_HasACodeThatEn16931Accepts()
    {
        foreach (string unit in StockUnits.All)
            Assert.True(UnitCodes.IsRec20(UnitCodes.For(unit, null)), unit);
    }

    [Fact]
    public void CommonCodes_AreAllAcceptedAndNamed()
    {
        Assert.Equal(UnitCodes.Common.Count, UnitCodes.Common.Distinct().Count());
        foreach (string code in UnitCodes.Common)
        {
            Assert.True(UnitCodes.IsRec20(code), code);
            Assert.NotEqual(code, UnitCodes.Name(code));
        }
    }

    [Fact]
    public void LineWithoutAUnit_CountsOnePiece()
    {
        Assert.Equal(UnitCodes.One, UnitCodes.For(null, null));
        Assert.Equal(UnitCodes.One, UnitCodes.For("  ", "KGM"));
    }

    [Fact]
    public void TypedUnit_UsesTheCodePickedForIt()
    {
        Assert.True(UnitCodes.NeedsPicking("Bottle"));
        Assert.Null(UnitCodes.For("Bottle", null));
        Assert.Null(UnitCodes.For("Bottle", "not a code"));
        Assert.Equal("XBO", UnitCodes.For("Bottle", "XBO"));
    }

    [Fact]
    public void TypedUnitThatIsACode_NeedsNoPicking()
    {
        Assert.False(UnitCodes.NeedsPicking("KWH"));
        Assert.Equal("KWH", UnitCodes.For("KWH", null));
        Assert.False(UnitCodes.IsRec20("kwh"));
    }
}
