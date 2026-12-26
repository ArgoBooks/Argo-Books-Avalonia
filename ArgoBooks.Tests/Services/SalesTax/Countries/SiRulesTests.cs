using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value is read from FURS guidance (Stopnje DDV Dec 2026, Splosno o DDV Nov 2026, SME Jan 2026, Mehanizem obrnjene davcne obveznosti Jan 2026, Racuni May 2026) and ZDDV-1 articles 66 and 66.b on PISRS, or worked by hand from them.
public class SiRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("SI");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("SI", Rules.Country);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.True(Rules.ReviewBy <= new DateTime(2027, 12, 21));
    }

    [Fact]
    public void StandardSale_22Percent_StopnjeDdvSection1()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("si-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal(22.00m, Tax("si-vat", 100.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(4.40m, Tax("si-vat", 19.99m, new DateTime(2027, 2, 15))); // 19.99 x 22% = 4.3978
    }

    [Fact]
    public void ReducedRates_95And5Percent_StopnjeDdvSection1()
    {
        Assert.Equal(19.00m, Tax("si-vat-9-5", 200.00m, new DateTime(2027, 2, 15)));
        Assert.Equal(10.00m, Tax("si-vat-5", 200.00m, new DateTime(2027, 2, 15)));
    }

    [Theory]
    [InlineData("groceries", "si-vat-9-5")] // Priloga I point 1, food and non-alcoholic drinks
    [InlineData("medicine", "si-vat-9-5")] // Priloga I point 3
    [InlineData("medicalDevices", "si-vat-9-5")] // Priloga I point 4
    [InlineData("passengerTransport", "si-vat-9-5")] // Priloga I point 5
    [InlineData("restaurantMeals", "si-vat-9-5")] // Priloga I point 6
    [InlineData("accommodation", "si-vat-9-5")] // Priloga I point 13
    [InlineData("books", "si-vat-5")] // Priloga IV point 1
    [InlineData("newspapers", "si-vat-5")] // Priloga IV point 1
    public void ProductKinds_UseTheRateOfTheirAnnex(string kind, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
    }

    [Theory]
    [InlineData("healthcare")] // Splosno o DDV 12.0: health care is exempt without a right to deduct
    [InlineData("education")] // Splosno o DDV 12.0: education is exempt
    public void ProductKinds_Exempt(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void ZeroExemptAndNoneCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment); // Splosno o DDV 12.0: export is a true exemption
    }

    [Fact]
    public void Rates_NoChangeAroundNewYear2027_StopnjeDdv16thEdition()
    {
        Assert.Equal(22m, Rules.Part("si-vat")!.PercentOn(new DateTime(2026, 12, 31)));
        Assert.Equal(22m, Rules.Part("si-vat")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(9.5m, Rules.Part("si-vat-9-5")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(5m, Rules.Part("si-vat-5")!.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(5m, Rules.Part("si-vat-5")!.PercentOn(new DateTime(2020, 1, 1))); // books moved from 9.5% to 5% on 1 January 2020
    }

    [Theory]
    [InlineData("meals", "si-vat-9-5")] // ZDDV-1 article 66 e): food, drink and lodging, at the 9.5% restaurant rate
    [InlineData("entertainment", "si-vat")] // ZDDV-1 article 66 d): hospitality and entertainment costs
    [InlineData("vehicles", "si-vat")] // ZDDV-1 article 66 c): passenger cars and motorcycles
    [InlineData("fuel", "si-vat")] // ZDDV-1 article 66 c): fuel and lubricants for those vehicles
    public void RestrictedPurchases_NothingClaimable_Article66(string kind, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(partId, part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Fact]
    public void ReverseCharge_ServiceFromAbroad_Article25And76()
    {
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal("si-vat", Assert.Single(purchase.Parts).PartId);
        Assert.Equal(220.00m, Tax("si-vat", 1000.00m, new DateTime(2027, 3, 1))); // 1,000 x 22%
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void ReverseCharge_SaleSideNote_RacuniSection3()
    {
        TaxCodeRule sale = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Contains("Obrnjena davčna obveznost", sale.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact]
    public void ReverseCharge_DomesticSectors_Article76a()
    {
        TaxCodeRule sale = Rules.Code("reverse-charge-domestic-sale")!;
        TaxCodeRule purchase = Rules.Code("reverse-charge-domestic-purchase")!;

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment); // the supplier charges no VAT
        Assert.False(sale.ForPurchases);
        Assert.Contains("Obrnjena davčna obveznost", sale.InvoiceNote);
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment); // the buyer accounts for it
        Assert.False(purchase.ForSales);
        Assert.Equal("si-vat", Assert.Single(purchase.Parts).PartId);
    }

    [Fact]
    public void PlaceOfSupply_GeneralRules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services); // Splosno o DDV 11.3
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
    }

    [Fact]
    public void CashBasis_AllowedUpTo400000_NoFlatSchemes()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods); // the SME exemption is a threshold, not a flat scheme

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed); // Splosno o DDV 15.10
    }

    [Fact]
    public void Frequencies_MonthlyOrQuarterly_SplosnoSection6_2()
    {
        TaxAgencyRule agency = Rules.Agency("si-furs")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency); // the first 12 months are monthly
        Assert.Equal("EUR", agency.Currency);
    }

    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, 2027, 2, 28, 2027, 3, 31)] // Splosno 6.3: the last working day of the next month; 31 Mar 2027 is a Wednesday
    [InlineData(SalesTaxFrequency.Monthly, 2027, 4, 30, 2027, 5, 31)] // 31 May 2027 is a Monday
    [InlineData(SalesTaxFrequency.Quarterly, 2027, 3, 31, 2027, 4, 30)] // 30 Apr 2027 is a Friday
    public void DueDates_LastDayOfTheNextMonth(SalesTaxFrequency frequency, int y, int m, int d, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), SalesTaxDueDates.For(Rules, "si-furs", new DateTime(y, m, d), frequency));
    }

    [Fact]
    public void Thresholds_SmallBusinessExemption_SmeAndSplosnoSection2()
    {
        Assert.Equal(60000m, Rules.Thresholds[0].Amount);
        Assert.Equal(ThresholdRule.CalendarYear, Rules.Thresholds[0].Basis);
        Assert.Null(Rules.Thresholds[0].Region);
        Assert.Equal("EUR", Rules.Thresholds[0].Currency);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 66000m && t.Basis == ThresholdRule.CalendarYear);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 0m); // a seller outside Slovenia registers before its first taxable sale
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "ZDDV-1 art. 44: financial services, insurance and the letting of immovable property are exempt")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCode(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }
}
