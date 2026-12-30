using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class AeRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("AE");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"AE has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Claimable(string codeId, decimal amount)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero)
            * (p.ClaimableShare ?? Rules.Part(p.PartId)!.ClaimableShare));
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ae-fta")!.Due.Single(d => d.Frequency == frequency);
        Assert.Equal(DueRule.DaysAfterEnd, rule.Rule);
        return periodEnd.AddDays(rule.Days!.Value);
    }

    // Decree-Law Art. 3: 5% on any supply or import. Hand sum: 1,000.00 x 5% = 50.00.
    [Fact]
    public void StandardSale_FivePercent()
    {
        Assert.Equal(50.00m, Tax("standard", 1000.00m, SaleDate));
        Assert.Equal("ae-fta", Rules.Part("ae-vat")!.AgencyId);
    }

    // Hand sum: 210.50 x 5% = 10.525, rounded half away from zero to 10.53 (Exec. Reg. Art. 61 allows rounding to the nearest fils).
    [Fact]
    public void StandardSale_RoundsToTheFils()
    {
        Assert.Equal(10.53m, Tax("standard", 210.50m, SaleDate));
    }

    // Decree-Law Art. 3 and header: the 5% applies from 1 January 2018; there is no rate before it.
    [Fact]
    public void RateStartsOn1January2018()
    {
        TaxPartRule vat = Rules.Part("ae-vat")!;

        Assert.Null(vat.PercentOn(new DateTime(2017, 12, 31)));
        Assert.Equal(5m, vat.PercentOn(new DateTime(2018, 1, 1)));
        Assert.Equal(5m, vat.PercentOn(new DateTime(2027, 12, 31)));
    }

    // Decree-Law Art. 45: zero-rated supplies charge no tax.
    [Fact]
    public void ZeroRatedSale_NoTax()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(0m, Tax("zero", 1000.00m, SaleDate));
    }

    // Decree-Law Art. 46: financial services, residential sale or lease, bare land are exempt.
    [Theory]
    [InlineData("exempt")]
    [InlineData("exempt-residential-rent")]
    [InlineData("exempt-land")]
    [InlineData("exempt-financial-services")]
    public void ExemptCodes_NoTax(string codeId)
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code(codeId)!.Treatment);
        Assert.Equal(0m, Tax(codeId, 1000.00m, SaleDate));
    }

    [Theory]
    [InlineData("residentialRent", "exempt-residential-rent")]
    [InlineData("land", "exempt-land")]
    [InlineData("financialServices", "exempt-financial-services")]
    public void ExemptKinds_MapToCodes(string kind, string codeId)
    {
        Assert.Equal(codeId, Rules.Codes.Single(c => c.ProductKind == kind).Id);
    }

    // Exec. Reg. Art. 53(1)(a): input tax on entertainment for people not employed by the business is non-recoverable.
    [Fact]
    public void EntertainmentPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(50.00m, Tax(code.Id, 1000.00m, SaleDate));
        Assert.Equal(0m, Claimable(code.Id, 1000.00m));
    }

    // Exec. Reg. Art. 53(1)(b): input tax on motor vehicles available for personal use is non-recoverable.
    [Fact]
    public void VehiclePurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(5000.00m, Tax(code.Id, 100000.00m, SaleDate));
        Assert.Equal(0m, Claimable(code.Id, 100000.00m));
    }

    // Decree-Law Art. 45(14) and Exec. Reg. Art. 41: preventive and basic healthcare services are zero-rated, so a clinic's sale carries no tax.
    [Fact]
    public void HealthcareSale_ZeroRated()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "healthcare");

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0m, Tax(code.Id, 1000.00m, SaleDate));
        Assert.Equal("AE:" + code.Id, SalesTaxTestRules.KindSale("AE", null, ["ae-fta"], "United Arab Emirates", null, "healthcare", SaleDate, isService: true).CodeId);
    }

    // Exec. Reg. Art. 59(1)(b): a tax invoice carries the supplier's Tax Registration Number, printed as TRN.
    [Fact]
    public void NumberLine_Trn()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United Arab Emirates";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "home", Country = "AE", AgencyId = "ae-fta", IsHome = true, Number = "100123456700003" });

        Assert.Equal(["TRN: 100123456700003"], SalesTaxRegistrations.NumberLines(data, SalesTaxTestRules.Service("AE")));
    }

    // Decree-Law Art. 54(1): input tax on goods and services used for taxable supplies is recoverable in full.
    [Fact]
    public void GeneralPurchase_FullyClaimable()
    {
        Assert.Equal(50.00m, Claimable("standard", 1000.00m));
        Assert.DoesNotContain(Rules.Code("standard")!.Parts, p => p.ClaimableShare is < 1);
        Assert.Equal(1m, Rules.Part("ae-vat")!.ClaimableShare);
    }

    // Decree-Law Art. 48 and Exec. Reg. Art. 48(4): tax is accounted for at the domestic rate. Hand sum: 2,000.00 x 5% = 100.00 owed and claimable.
    [Fact]
    public void ReverseCharge_ImportedServices()
    {
        Assert.Equal("reverse-charge", Rules.PlaceOfSupply.ImportedServicesCode);
        TaxCodeRule code = Rules.Code("reverse-charge")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(100.00m, Tax("reverse-charge", 2000.00m, SaleDate));
        Assert.Equal(100.00m, Claimable("reverse-charge", 2000.00m));
    }

    // Exec. Reg. Art. 48(3) and Art. 23: a foreign supplier's services to a UAE business are reverse charged; electronic services to consumers are taxed.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.DigitalOnly, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, foreign.GoodsToConsumers);
    }

    // Decree-Law Art. 45(1), Exec. Reg. Art. 30 and 31: exports of goods and services are zero-rated.
    [Fact]
    public void PlaceOfSupply_ExportsAreZeroRated()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        TaxCodeRule export = Rules.Code(place.ExportCode)!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Null(place.BusinessServicesAbroadCode);
    }

    // Decree-Law Art. 38: the advertised price includes the tax.
    [Fact]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("AED", Rules.Currency);
    }

    // Exec. Reg. Art. 62 and 64(1): three-month periods or as assigned, return due the 28th day after the period ends.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("ae-fta")!;

        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
    }

    [Fact]
    public void DueDates_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 4, 28), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 7, 28), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 28), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 5, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 4, 30)));
    }

    // Exec. Reg. Art. 7(1): AED 375,000 over the previous 12 months.
    [Fact]
    public void Threshold_Mandatory()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(375000m, threshold.Amount);
        Assert.Equal("AED", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Equal("ae-fta", threshold.AgencyId);
    }

    // The UAE has no cash accounting or small-business scheme in the Decree-Law or Executive Regulation.
    [Fact]
    public void NoSimplifiedSchemes()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
