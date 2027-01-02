using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class HuRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("HU");

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"HU has no code {id}.");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal Claimable(string codeId, string partId)
    {
        CodePartRule part = Code(codeId).Parts.Single(p => p.PartId == partId);
        return part.ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("hu-nav")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(Math.Min(rule.Day!.Value, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
    }

    [Fact(DisplayName = "Standard sale: Áfa tv. 82. § (1), 27% of 100.00 is 27.00")]
    public void StandardSale()
    {
        TaxCodeRule code = Code("standard");

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("hu-vat-27", Assert.Single(code.Parts).PartId);
        Assert.Equal(27.00m, Tax("hu-vat-27", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Tax in a price: Áfa tv. 83. § (a), 21.26% of a 1,270.00 price is 270.00")]
    public void TaxShareOfTaxInclusivePrice()
    {
        Assert.Equal(270.00m, Math.Round(1270.00m * 21.26m / 100m, 2, MidpointRounding.AwayFromZero));
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("HUF", Rules.Currency);
    }

    [Fact(DisplayName = "Reduced 18%: Áfa tv. 82. § (3) and annex 3/A, 33.33 gives 6.00")]
    public void Reduced18()
    {
        TaxCodeRule code = Code("reduced-18");

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("hu-vat-18", Assert.Single(code.Parts).PartId);
        Assert.Equal(6.00m, Tax("hu-vat-18", 33.33m, SaleDate));
    }

    [Fact(DisplayName = "Reduced 5%: Áfa tv. 82. § (2) and annex 3, 19.99 gives 1.00")]
    public void Reduced5()
    {
        TaxCodeRule code = Code("reduced-5");

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("hu-vat-5", Assert.Single(code.Parts).PartId);
        Assert.Equal(1.00m, Tax("hu-vat-5", 19.99m, SaleDate));
    }

    [Theory(DisplayName = "Annex 3 goods and services at 5% by product kind")]
    [InlineData("restaurant", "restaurantMeals")]
    [InlineData("accommodation", "accommodation")]
    [InlineData("books", "books")]
    [InlineData("medicine", "medicine")]
    public void FivePercentKinds(string codeId, string kind)
    {
        TaxCodeRule code = Code(codeId);

        Assert.Equal(kind, code.ProductKind);
        Assert.Equal("hu-vat-5", Assert.Single(code.Parts).PartId);
        Assert.True(code.ForSales);
    }

    [Fact(DisplayName = "Daily newspapers: Áfa tv. 82. § (4) and annex 3/B row 1, zero rate")]
    public void DailyNewspapersAreZeroRated()
    {
        TaxCodeRule code = Code("newspapers");

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal("newspapers", code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "Exempt activities: Áfa tv. 85. § and 86. § (1) by product kind")]
    [InlineData("exempt-financial", "financialServices")]
    [InlineData("exempt-insurance", "insurance")]
    [InlineData("exempt-education", "education")]
    [InlineData("exempt-healthcare", "healthcare")]
    [InlineData("exempt-rent", "residentialRent")]
    [InlineData("exempt-land", "land")]
    public void ExemptKinds(string codeId, string kind)
    {
        TaxCodeRule code = Code(codeId);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Small-business exemption: Áfa tv. 187. § (2), no tax charged")]
    public void SmallBusinessExemptSale()
    {
        TaxCodeRule code = Code("small-business");

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.IsDefault);
    }

    [Fact(DisplayName = "Prescription-only medicines: 5% before 2026-09-01, 0% from it (2026. évi XL. törvény, annex 3/B row 2)")]
    public void RateChange_PrescriptionMedicine()
    {
        TaxPartRule part = Rules.Part("hu-vat-rx-medicine")!;
        TaxCodeRule code = Code("rx-medicine");

        Assert.Equal("hu-vat-rx-medicine", Assert.Single(code.Parts).PartId);
        Assert.Equal(5m, part.PercentOn(new DateTime(2026, 8, 31)));
        Assert.Equal(0m, part.PercentOn(new DateTime(2026, 9, 1)));
        Assert.Equal(5.00m, Tax("hu-vat-rx-medicine", 100.00m, new DateTime(2026, 8, 31)));
        Assert.Equal(0.00m, Tax("hu-vat-rx-medicine", 100.00m, new DateTime(2026, 9, 1)));
    }

    [Fact(DisplayName = "The three main rates were already in force on 2017-01-01 and have not changed since (Áfa tv. 82. §)")]
    public void MainRatesAreSteady()
    {
        foreach ((string id, decimal percent) in new[] { ("hu-vat-27", 27m), ("hu-vat-18", 18m), ("hu-vat-5", 5m) })
        {
            TaxPartRule part = Rules.Part(id)!;
            Assert.Equal(percent, part.PercentOn(new DateTime(2017, 1, 1)));
            Assert.Equal(percent, part.PercentOn(new DateTime(2027, 12, 31)));
            Assert.Null(part.PercentOn(new DateTime(2016, 12, 31)));
        }
    }

    [Theory(DisplayName = "Input tax claim: Áfa tv. 124. § (1) to (4) by purchase kind")]
    [InlineData("meals-5", "hu-vat-5", "meals", 0)]
    [InlineData("entertainment", "hu-vat-27", "entertainment", 0)]
    [InlineData("fuel", "hu-vat-27", "fuel", 0)]
    [InlineData("vehicle-running", "hu-vat-27", "vehicles", 50)]
    [InlineData("phone", "hu-vat-27", "phone", 70)]
    public void PartlyClaimablePurchases(string codeId, string partId, string kind, int claimPercent)
    {
        TaxCodeRule code = Code(codeId);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(kind, code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
        Assert.Equal(claimPercent / 100m, Claimable(codeId, partId));
    }

    [Fact(DisplayName = "Passenger car purchase: Áfa tv. 124. § (1) d), nothing claimable")]
    public void PassengerCarPurchase()
    {
        TaxCodeRule code = Code("car-purchase");

        Assert.Equal(0m, Claimable("car-purchase", "hu-vat-27"));
        Assert.False(code.ForSales);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
    }

    [Fact(DisplayName = "Purchase of services from a supplier abroad: Áfa tv. 140. § a), the buyer pays 27% and claims it back")]
    public void ReverseCharge_ServicesFromAbroad()
    {
        TaxCodeRule code = Code("reverse-charge-purchase");

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("hu-vat-27", Assert.Single(code.Parts).PartId);
        Assert.Equal(1m, Claimable("reverse-charge-purchase", "hu-vat-27"));
        Assert.False(code.ForSales);
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Equal(27.00m, Tax("hu-vat-27", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Sale of services to a business abroad: Áfa tv. 37. § (1) and 169. § n), no Hungarian VAT and the words fordított adózás")]
    public void ReverseCharge_SaleSideNote()
    {
        TaxCodeRule code = Code("services-abroad");

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal("Fordított adózás", code.InvoiceNote);
        Assert.False(code.ForPurchases);
        Assert.Equal("services-abroad", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "Domestic reverse charge: Áfa tv. 142. § (1) and (7), the seller's invoice carries no VAT and the buyer pays 27%")]
    public void DomesticReverseCharge()
    {
        TaxCodeRule sale = Code("domestic-reverse-charge-sale");
        TaxCodeRule purchase = Code("domestic-reverse-charge-purchase");

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.Equal("Fordított adózás", sale.InvoiceNote);
        Assert.False(sale.ForPurchases);
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal("hu-vat-27", Assert.Single(purchase.Parts).PartId);
        Assert.False(purchase.ForSales);
        Assert.Equal(1m, Claimable("domestic-reverse-charge-purchase", "hu-vat-27"));
    }

    [Fact(DisplayName = "Cash accounting: Áfa tv. 196/B. § to 196/C. §, the regular method allows it")]
    public void CashAccountingAllowed()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact(DisplayName = "No flat-rate scheme in Hungarian VAT: the small-business exemption is a code, not a filing method")]
    public void NoSimplifiedScheme()
    {
        Assert.DoesNotContain(Rules.FilingMethods, m => m.Kind != FilingMethodKind.Regular);
    }

    [Fact(DisplayName = "Frequencies: Art. 2. melléklet B) 3.1, monthly, quarterly and yearly, quarterly by default")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("hu-nav")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal("HUF", agency.Currency);
    }

    [Fact(DisplayName = "Monthly due date: Art. 2. melléklet B) 1.1, January 2027 is due on 20 February 2027")]
    public void DueDate_Monthly()
    {
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 7, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
    }

    [Fact(DisplayName = "Quarterly due date: Art. 2. melléklet B) 1.1, the quarter ending 2027-03-31 is due on 20 April 2027")]
    public void DueDate_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 4, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 1, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
    }

    [Fact(DisplayName = "Yearly due date: Art. 2. melléklet B) 2.1, 2026 is due on 25 February 2027")]
    public void DueDate_Yearly()
    {
        Assert.Equal(new DateTime(2027, 2, 25), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2028, 2, 25), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "Due dates go through SalesTaxDueDates the same way")]
    public void DueDate_ThroughService()
    {
        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(Rules, "hu-nav", new DateTime(2027, 3, 31), SalesTaxFrequency.Quarterly));
        Assert.Equal(new DateTime(2027, 2, 25), SalesTaxDueDates.For(Rules, "hu-nav", new DateTime(2026, 12, 31), SalesTaxFrequency.Yearly));
    }

    [Fact(DisplayName = "Place of supply: Áfa tv. 26. § goods, 37. § (2) services to consumers, 98. § exports and 89. § EU supplies")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Code("export").Treatment);
        Assert.False(Code("export").ForPurchases);
        Assert.Equal(TaxTreatment.ZeroRated, Code("eu-supply").Treatment);
        Assert.False(Code("eu-supply").ForPurchases);
    }

    [Fact(DisplayName = "Goods sold to a consumer outside the EU take the zero-rated export code (Áfa tv. 98. §)")]
    public void PlaceOfSupply_ExportOfGoodsToConsumer()
    {
        TaxChoice choice = SalesTaxTestRules.SaleTo("HU", "United States", SaleDate);

        Assert.Equal("HU:export", choice.CodeId);
    }

    [Fact(DisplayName = "Foreign sellers: Áfa tv. 12/B. §, 45/A. § and 140. §")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, foreign.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Small-business exemption limit: Áfa tv. 378. § and 188. § (2), HUF 22,000,000 for 2027")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("hu-nav", threshold.AgencyId);
        Assert.Equal(22_000_000m, threshold.Amount);
        Assert.Equal("HUF", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Null(threshold.Region);
    }

    [Fact(DisplayName = "The file is a member of the EU and is ready")]
    public void MemberOfEu()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("HU", Rules.Country);
        Assert.Null(Rules.Bloc);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
