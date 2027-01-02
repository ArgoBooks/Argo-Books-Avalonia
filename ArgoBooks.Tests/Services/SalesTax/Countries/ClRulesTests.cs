using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ClRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CL");

    private static decimal Tax(decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part("cl-iva")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    // DL 825 art. 14: tax of 19% on the taxable base.
    [Fact]
    public void StandardSale_19Percent_DL825Art14()
    {
        Assert.Equal(19.00m, Tax(100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(190m, Tax(1000m, new DateTime(2027, 2, 15)));
        Assert.Equal("cl-sii", Rules.Part("cl-iva")!.AgencyId);
    }

    // DL 825 art. 14 note: the 19% applies from 2003-10-01, so the day before has no rate in the file.
    [Fact]
    public void Rate_StartsOn2003_10_01()
    {
        Assert.Null(Rules.Part("cl-iva")!.PercentOn(new DateTime(2003, 9, 30)));
        Assert.Equal(19m, Rules.Part("cl-iva")!.PercentOn(new DateTime(2003, 10, 1)));
    }

    // DL 825 art. 23 no. 4: no credit for cars, station wagons and the fuel, lubricants, spare parts and repairs to keep them.
    [Theory]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void VehicleAndFuelPurchases_NoCredit_DL825Art23No4(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        var part = Assert.Single(code.Parts);
        Assert.Equal("cl-iva", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    // DL 825 art. 23 no. 1: IVA charged on invoices for ordinary business purchases gives credit in full.
    [Fact]
    public void GeneralPurchase_FullCredit_DL825Art23No1()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.IsDefault && c.Treatment == TaxTreatment.Standard);
        Assert.Equal("standard", code.Id);
        Assert.True(code.ForPurchases);
        Assert.Equal(1m, Rules.Part("cl-iva")!.ClaimableShare);
        Assert.Null(code.Parts.Single().ClaimableShare);
    }

    // SII F29 page: the return covers sales, purchases, exempt sales and exports; exports carry no IVA here.
    [Fact]
    public void ExportAndExemptCodes_HaveNoParts()
    {
        Assert.Empty(Rules.Code("export")!.Parts);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Empty(Rules.Code("exempt")!.Parts);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
    }

    [Fact]
    public void PlaceOfSupply_HomeSaleExportAndAbroad()
    {
        Assert.Equal("customer", Rules.PlaceOfSupply.Goods);
        Assert.Equal("customer", Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    // SII FAQ (Ley 21.713): sellers abroad charge IVA on remote services and on goods up to USD 500; DL 825 art. 11 e) makes a business buyer pay it on services.
    [Fact]
    public void ForeignSellers_OweIvaToConsumers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    // DL 825 art. 64 note and SII F29 page: 20th online, 28th for a return with no movement, 12th when paid at a collecting institution.
    [Theory]
    [InlineData("regular", 2027, 1, 2027, 2, 20)]
    [InlineData("regular", 2027, 12, 2028, 1, 20)]
    [InlineData("no-movement", 2027, 1, 2027, 2, 28)]
    [InlineData("no-movement", 2027, 6, 2027, 7, 28)]
    [InlineData("in-person", 2027, 1, 2027, 2, 12)]
    [InlineData("in-person", 2027, 12, 2028, 1, 12)]
    public void MonthlyDue_ByFilingMethod_DL825Art64(string method, int y, int m, int dy, int dm, int dd)
    {
        TaxAgencyRule agency = Rules.Agency("cl-sii")!;
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(["regular", "no-movement", "in-person"], agency.FilingMethods);
        var periodEnd = new DateTime(y, m, DateTime.DaysInMonth(y, m));
        Assert.Equal(new DateTime(dy, dm, dd), SalesTaxDueDates.For(Rules, "cl-sii", periodEnd, SalesTaxFrequency.Monthly, null, method));
    }

    [Fact]
    public void NoRegistrationThreshold_NoneInSources()
    {
        Assert.Empty(Rules.Thresholds);
    }

    [Fact]
    public void Currency_Clp_PricesIncludeTax()
    {
        Assert.Equal("CLP", Rules.Currency);
        Assert.Equal("CLP", Rules.Agency("cl-sii")!.Currency);
    }

    [Fact]
    public void RulesAreValid()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
