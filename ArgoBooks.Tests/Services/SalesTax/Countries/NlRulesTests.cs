using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class NlRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("NL");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal CodeTax(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Tax(p.PartId, amount, date));

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("nl-bd")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddMonths(1).AddDays(-1);
    }

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    [Fact(DisplayName = "Standard sale: 21% of 100.00 is 21.00 (BD Btw-tarieven)")]
    public void StandardSale() => Assert.Equal(21.00m, CodeTax("standard", 100.00m, SaleDate));

    [Fact(DisplayName = "Reduced sale: 9% of 100.00 is 9.00 (BD Btw-tarieven)")]
    public void ReducedSale() => Assert.Equal(9.00m, CodeTax("reduced", 100.00m, SaleDate));

    [Fact(DisplayName = "Standard is the default sales code (BD Btw-tarieven)")]
    public void StandardIsDefault() => Assert.Equal("standard", Rules.Codes.Single(c => c.IsDefault && c.ForSales).Id);

    [Fact(DisplayName = "Zero-rated, export and exempt charge nothing (BD Btw-tarieven)")]
    public void UntaxedCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact(DisplayName = "Groceries, books, newspapers and medicine are 9% (BD Btw-tarieven)")]
    public void ReducedKinds()
    {
        foreach (string kind in new[] { "groceries", "books", "newspapers", "medicine" })
        {
            TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);
            Assert.Equal(9.00m, CodeTax(code.Id, 100.00m, SaleDate));
        }
    }

    [Fact(DisplayName = "Accommodation: 9% on 2025-12-31, 21% on 2026-01-01 (BD btw-logies news 2025-10-30)")]
    public void AccommodationRateChange()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "accommodation");

        Assert.Equal(9.00m, CodeTax(code.Id, 100.00m, new DateTime(2025, 12, 31)));
        Assert.Equal(21.00m, CodeTax(code.Id, 100.00m, new DateTime(2026, 1, 1)));
    }

    [Fact(DisplayName = "All-in stay of 150.00: 120.00 at 21% and 30.00 at 9% (BD btw-logies news worked example)")]
    public void AllInStayExample()
    {
        DateTime date = new(2026, 6, 1);
        Assert.Equal(25.20m, Tax("nl-vat-accommodation", 120.00m, date));
        Assert.Equal(2.70m, Tax("nl-vat-reduced", 30.00m, date));
    }

    [Fact(DisplayName = "Breakfast sold separately stays 9% in 2026 (BD btw-logies news)")]
    public void BreakfastStaysReduced() => Assert.Equal(9.00m, CodeTax("reduced", 100.00m, new DateTime(2026, 6, 1)));

    [Fact(DisplayName = "Restaurant meals bought are not claimable at 9% or 21% (BD Btw aftrekken bij uitgaven in de horeca)")]
    public void MealsNotClaimable()
    {
        foreach (string id in new[] { "meals", "meals-standard" })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            Assert.Equal(0m, code.Parts.Single().ClaimableShare);
            Assert.False(code.ForSales);
        }

        Assert.Equal("meals", Rules.Code("meals")!.PurchaseKind);
        Assert.Equal(9.00m, CodeTax("meals", 100.00m, SaleDate));
        Assert.Equal(21.00m, CodeTax("meals-standard", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Services bought from abroad are reverse charged at 21% and the sale side is zero-rated with a note (BD Verlegging bij zakendoen met het buitenland)")]
    public void ReverseCharge()
    {
        TaxCodeRule purchase = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        TaxCodeRule sale = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(21.00m, CodeTax(purchase.Id, 100.00m, SaleDate));
        Assert.False(purchase.ForSales);
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Equal("Btw verlegd", sale.InvoiceNote);
    }

    [Fact(DisplayName = "Place of supply: goods follow the customer, services follow the business (BD Verlegging bij zakendoen met het buitenland)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
    }

    [Fact(DisplayName = "A seller abroad owes Dutch VAT on goods and services to consumers and reverse charges for businesses (BD Btw voor buitenlandse ondernemers)")]
    public void ForeignSellers()
    {
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Consumer prices include VAT (ACM Prijzen vermelden)")]
    public void PricesIncludeTax() => Assert.True(Rules.PricesIncludeTax);

    [Fact(DisplayName = "KOR limit is 20,000 EUR a calendar year (BD KOR voorwaarden)")]
    public void KorThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);
        Assert.Equal(20000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact(DisplayName = "KOR sellers charge no VAT (BD KOR voorwaarden)")]
    public void KorCode() => Assert.Equal(TaxTreatment.Exempt, Rules.Code("kor")!.Treatment);

    [Fact(DisplayName = "Frequencies are monthly, quarterly and yearly, quarterly by default (BD Btw-aangifte waar moet u aan denken)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("nl-bd")!;
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
    }

    [Fact(DisplayName = "Monthly January 2027 return is due 2027-02-28 (BD: last day of the month after the period)")]
    public void MonthlyDue() => Assert.Equal(new DateTime(2027, 2, 28), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));

    [Fact(DisplayName = "Quarterly Q1 2027 return is due 2027-04-30 (BD: last day of the month after the quarter)")]
    public void QuarterlyDue() => Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));

    [Fact(DisplayName = "Quarterly Q4 2027 return is due 2028-01-31 (BD: last day of the month after the quarter)")]
    public void QuarterlyDueAcrossYear() => Assert.Equal(new DateTime(2028, 1, 31), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));

    [Fact(DisplayName = "Yearly 2026 return is due before 1 April, so 2027-03-31 (BD Btw-aangifte waar moet u aan denken)")]
    public void YearlyDue() => Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));

    [Fact(DisplayName = "Cash basis is allowed (BD Voor wie geldt het kasstelsel)")]
    public void CashBasis() => Assert.True(Rules.FilingMethods.Single(m => m.IsDefault).CashBasisAllowed);

    [Fact]
    public void RulesAreValid() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));

    [Fact]
    public void IsAnEuMember() => Assert.Equal("EU", Rules.MemberOf);

    [Theory(DisplayName = "VAT Directive art. 132(1)(b), (c), (i), (j) and 135(1)(a) to (g) and (l): health care, education, financial services, insurance and residential letting are exempt")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCode(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "Belastingdienst btw-tarief voedingsmiddelen and personenvervoer: food and soft drinks in restaurants and passenger transport are at 9%")]
    [InlineData("restaurantMeals")]
    [InlineData("passengerTransport")]
    public void ReducedKinds_TakeNinePercent(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(9m, SalesTaxTestRules.PercentOf(Rules, code.Id, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "VAT Directive art. 58: digital services to a consumer outside the EU are supplied where the consumer is, so no BTW is charged")]
    public void DigitalServices_ToACanadianConsumer_ChargeNoDutchVat()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("NL", null, ["nl-bd"], "Canada", null, "digitalServices", new DateTime(2027, 3, 15), true);

        Assert.Equal("NL:none", choice.CodeId);
        Assert.True(choice.Unregistered);
    }

    [Theory(DisplayName = "Wet OB Tabel I codes at 9% are reduced, not standard, treatments")]
    [InlineData("reduced")]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("medicine")]
    [InlineData("restaurant-meals")]
    [InlineData("passenger-transport")]
    public void NinePercentCodes_AreReduced(string codeId)
    {
        Assert.Equal(TaxTreatment.Reduced, Rules.Code(codeId)!.Treatment);
        Assert.Equal(9m, CodeTax(codeId, 100m, SaleDate));
    }

    [Fact(DisplayName = "KOR: a filing method under which sales owe no BTW and purchases claim none (Wet OB art. 25)")]
    public void KorMethod()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "kor");
        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal("kor", method.DefaultSalesCode);
        Assert.Contains("20,000", Assert.Single(method.Rates).Name);
    }
}
