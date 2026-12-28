using ArgoBooks.Core.Data;
using Xunit;

namespace ArgoBooks.Tests.Data;

public class GstStatesTests
{
    [Fact]
    public void EveryIndianStateHasAGstCode()
    {
        Assert.Equal(36, GstStates.States.Count);
        foreach (var state in GstStates.States)
            Assert.Equal(state.Name, RegionCodes.NameOf("IN", state.IsoCode!));
    }

    [Fact]
    public void StatesShowTheirCode()
    {
        var maharashtra = GstStates.ByCode("27")!;

        Assert.Equal("Maharashtra (27)", maharashtra.Label);
        Assert.Equal("27-Maharashtra", maharashtra.PlaceOfSupply);
    }

    [Theory]
    [InlineData("27AKXPD4821M1ZM", "Maharashtra")]
    [InlineData("30AACCG4410H1ZB", "Goa")]
    [InlineData("26AKXPD4821M1ZO", "Dadra and Nagar Haveli and Daman and Diu")]
    [InlineData("37AKXPD4821M1ZL", "Andhra Pradesh")]
    [InlineData("97AKXPD4821M1ZF", "Other Territory")]
    public void GstinNamesItsState(string gstin, string state)
    {
        Assert.Equal(state, GstStates.ForGstin(gstin)?.Name);
    }

    // Daman and Diu's 25 GSTINs were replaced by 26 ones when the territories merged, and GST began after Andhra Pradesh moved to 37.
    [Theory]
    [InlineData("")]
    [InlineData("7")]
    [InlineData("AB1234")]
    [InlineData("25AKXPD4821M1ZQ")]
    [InlineData("28AKXPD4821M1ZK")]
    [InlineData("96AKXPD4821M1ZH")]
    [InlineData("9917SGP29001OST")]
    public void GstinWithoutAStateCode_NamesNone(string gstin)
    {
        Assert.Null(GstStates.ForGstin(gstin));
    }

    [Theory]
    [InlineData("25")]
    [InlineData("28")]
    [InlineData("99")]
    public void CodesNoPlaceOfSupplyUses_NameNone(string code)
    {
        Assert.Null(GstStates.ByCode(code));
    }

    [Theory]
    [InlineData("MH", "27")]
    [InlineData("Maharashtra", "27")]
    [InlineData("Orissa", "21")]
    [InlineData("TG", "36")]
    public void RegionNamesItsState(string region, string code)
    {
        Assert.Equal(code, GstStates.ForRegion(region)?.Code);
    }

    [Fact]
    public void ExportHasItsOwnPlaceOfSupply()
    {
        Assert.Equal("Other Country", GstStates.ByCode(GstStates.OtherCountryCode)?.Name);
        Assert.DoesNotContain(GstStates.States, s => s.Code == GstStates.OtherCountryCode);
    }
}
