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
    [InlineData("27AKXPD4821M1Z6", "Maharashtra")]
    [InlineData("30AACCG4410H1ZQ", "Goa")]
    [InlineData("25ABCDE1234F1Z5", "Dadra and Nagar Haveli and Daman and Diu")]
    [InlineData("28ABCDE1234F1Z5", "Andhra Pradesh")]
    public void GstinNamesItsState(string gstin, string state)
    {
        Assert.Equal(state, GstStates.ForGstin(gstin)?.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("7")]
    [InlineData("AB1234")]
    [InlineData("99AKXPD4821M1Z6")]
    public void GstinWithoutAStateCode_NamesNone(string gstin)
    {
        Assert.Null(GstStates.ForGstin(gstin));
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
