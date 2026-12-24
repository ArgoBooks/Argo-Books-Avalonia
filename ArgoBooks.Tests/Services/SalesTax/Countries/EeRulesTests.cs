using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class EeRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("EE");

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal CodeTax(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Tax(p.PartId, amount, date));

    private static TaxCodeRule ForProduct(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule ForPurchase(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    [Fact(DisplayName = "Standard sale: 24% of 100.00 is 24.00 (EMTA Üldine käibemaksumäär; KMS § 15 lg 1)")]
    public void StandardSale() => Assert.Equal(24.00m, CodeTax("standard", 100.00m, SaleDate));

    [Fact(DisplayName = "Standard is the default sales code (EMTA Üldine käibemaksumäär)")]
    public void StandardIsDefault() => Assert.Equal("standard", Rules.Codes.Single(c => c.IsDefault && c.ForSales).Id);

    [Fact(DisplayName = "Standard rate is still 24% on 2027-01-01, the day the 2027 consolidated VAT Act takes effect (KMS RT I, 01.12.2026, 2)")]
    public void StandardRateIn2027() => Assert.Equal(24.00m, CodeTax("standard", 100.00m, new DateTime(2027, 1, 1)));

    [Fact(DisplayName = "Standard rate: 22% on 2025-06-30, 24% on 2025-07-01 (EMTA Üldine käibemaksumäär: from 01.07.2025 the rate is 24%)")]
    public void StandardRateChange()
    {
        Assert.Equal(22.00m, CodeTax("standard", 100.00m, new DateTime(2025, 6, 30)));
        Assert.Equal(24.00m, CodeTax("standard", 100.00m, new DateTime(2025, 7, 1)));
    }

    [Fact(DisplayName = "Standard rate was 22% during 2024 (EMTA form KMD 2024: 22% of line 1)")]
    public void StandardRateIn2024() => Assert.Equal(22.00m, CodeTax("standard", 100.00m, new DateTime(2024, 3, 1)));

    [Fact(DisplayName = "Accommodation: 13% of 100.00 is 13.00 from 2025-01-01 (EMTA 13% turnover; KMS § 15 lg 1.1)")]
    public void Accommodation()
    {
        TaxCodeRule code = ForProduct("accommodation");
        Assert.Equal(13.00m, CodeTax(code.Id, 100.00m, new DateTime(2025, 1, 1)));
        Assert.Equal(13.00m, CodeTax(code.Id, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Books and medicines are 9% (EMTA 9% turnover; KMS § 15 lg 2 p 1 and 2)")]
    public void BooksAndMedicine()
    {
        Assert.Equal(9.00m, CodeTax(ForProduct("books").Id, 100.00m, SaleDate));
        Assert.Equal(9.00m, CodeTax(ForProduct("medicine").Id, 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Press: 5% on 2024-12-31 and 9% on 2025-01-01 (EMTA 9% turnover: 5% from 2022-08-01 to 2024-12-31, 9% again from 2025-01-01)")]
    public void PressRateChange()
    {
        TaxCodeRule code = ForProduct("newspapers");
        Assert.Equal(5.00m, CodeTax(code.Id, 100.00m, new DateTime(2024, 12, 31)));
        Assert.Equal(9.00m, CodeTax(code.Id, 100.00m, new DateTime(2025, 1, 1)));
        Assert.Equal(5.00m, CodeTax(code.Id, 100.00m, new DateTime(2022, 8, 1)));
    }

    [Fact(DisplayName = "General reduced code charges 9% (EMTA 9% turnover)")]
    public void ReducedCode()
    {
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced")!.Treatment);
        Assert.Equal(9.00m, CodeTax("reduced", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "Zero-rated and export charge nothing (EMTA 0% turnover, goods; KMS § 15 lg 3)")]
    public void ZeroRatedCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Empty(Rules.Code("export")!.Parts);
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    [Fact(DisplayName = "Exempt: healthcare, education, insurance, financial services and rent of property (EMTA Maksuvabad teenused ja erikord; KMS § 16)")]
    public void ExemptKinds()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        foreach (string kind in new[] { "healthcare", "education", "insurance", "financialServices", "residentialRent" })
        {
            TaxCodeRule code = ForProduct(kind);
            Assert.Equal(TaxTreatment.Exempt, code.Treatment);
            Assert.Empty(code.Parts);
        }
    }

    [Fact(DisplayName = "Meals and guests bought: input VAT not deductible, 24.00 on 100.00 and 0% claimable (EMTA Sisendkäibemaksu mahaarvamise piirangud; KMS § 30 lg 1)")]
    public void MealsNotClaimable()
    {
        foreach (string kind in new[] { "meals", "entertainment" })
        {
            TaxCodeRule code = ForPurchase(kind);
            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            Assert.Equal(0m, code.Parts.Single().ClaimableShare);
            Assert.False(code.ForSales);
            Assert.Equal(24.00m, CodeTax(code.Id, 100.00m, SaleDate));
        }
    }

    [Fact(DisplayName = "Passenger car and its fuel: 50% of input VAT is deductible, so 6.00 of 12.00 (EMTA Sõiduautodega seotud käibemaksuarvestus; KMS § 30 lg 3)")]
    public void PassengerCarHalf()
    {
        foreach (string kind in new[] { "vehicles", "fuel" })
        {
            TaxCodeRule code = ForPurchase(kind);
            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            Assert.Equal(0.5m, code.Parts.Single().ClaimableShare);
            Assert.Equal(12.00m, CodeTax(code.Id, 50.00m, SaleDate));
            Assert.Equal(6.00m, CodeTax(code.Id, 50.00m, SaleDate) * code.Parts.Single().ClaimableShare!.Value);
        }
    }

    [Fact(DisplayName = "Fuel 50.00 + VAT 12.00 with 60% taxable use: 12 x 0.5 x 0.6 = 3.60 (EMTA Sõiduautodega seotud käibemaksuarvestus, example 1)")]
    public void PassengerCarFuelExample()
    {
        TaxCodeRule fuel = ForPurchase("fuel");
        decimal vat = CodeTax(fuel.Id, 50.00m, SaleDate);
        Assert.Equal(12.00m, vat);
        Assert.Equal(3.60m, vat * fuel.Parts.Single().ClaimableShare!.Value * 0.6m);
    }

    [Fact(DisplayName = "Services bought from abroad are reverse charged at 24% and the sale side is zero-rated with the note pöördmaksustamine (KMS § 37 lg 8 p 2; EMTA Isik, kellel puudub Eestis püsiv tegevuskoht)")]
    public void ReverseCharge()
    {
        TaxCodeRule purchase = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        TaxCodeRule sale = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(24.00m, CodeTax(purchase.Id, 100.00m, SaleDate));
        Assert.False(purchase.ForSales);
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Equal("pöördmaksustamine", sale.InvoiceNote);
    }

    [Fact(DisplayName = "Place of supply: goods follow the customer, services follow the business, exports are zero-rated (EMTA Käibe tekkimise koht ei ole Eesti; KMS § 15 lg 3 p 1)")]
    public void PlaceOfSupply()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact(DisplayName = "A seller abroad owes Estonian VAT to consumers at once and the Estonian business buyer reverse charges (EMTA Isik, kellel puudub Eestis püsiv tegevuskoht)")]
    public void ForeignSellers()
    {
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Consumer prices include VAT (Hinna avaldamise määrus § 2 lg 3: the sale price includes VAT)")]
    public void PricesIncludeTax() => Assert.True(Rules.PricesIncludeTax);

    [Fact(DisplayName = "Registration threshold is 40,000 EUR of turnover from the start of the calendar year (EMTA Maksukohustuslasena registreerimise kohustus; KMS § 19 lg 1)")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.Amount == 40000m);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("ee-emta", threshold.AgencyId);
    }

    [Fact(DisplayName = "Cash accounting needs turnover of 200,000 EUR or less in the last and the current calendar year (EMTA Kassapõhine käibemaksuarvestus; KMS § 44)")]
    public void CashBasisThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.Amount == 200000m);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact(DisplayName = "Cash accounting is allowed (EMTA Kassapõhine käibemaksuarvestus)")]
    public void CashBasis() => Assert.True(Rules.FilingMethods.Single(m => m.IsDefault).CashBasisAllowed);

    [Fact(DisplayName = "There is no flat or simplified scheme, only the regular method (EMTA: below 40,000 EUR a business is not registered)")]
    public void OnlyRegularMethod() => Assert.Equal(FilingMethodKind.Regular, Assert.Single(Rules.FilingMethods).Kind);

    [Fact(DisplayName = "The only frequency is monthly (EMTA Maksustamisperiood: the period is the calendar month; KMS § 27 lg 1)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("ee-emta")!;
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
    }

    [Fact(DisplayName = "January 2027 return is due 2027-02-20 (EMTA Maksustamisperiood: the 20th of the next month)")]
    public void MonthlyDue() =>
        Assert.Equal(new DateTime(2027, 2, 20), SalesTaxDueDates.For(Rules, "ee-emta", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));

    [Fact(DisplayName = "March 2027 return is due 2027-04-20 (EMTA Maksustamisperiood)")]
    public void MonthlyDueInApril() =>
        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(Rules, "ee-emta", new DateTime(2027, 3, 31), SalesTaxFrequency.Monthly));

    [Fact(DisplayName = "December 2027 return is due 2028-01-20 (EMTA Maksustamisperiood)")]
    public void MonthlyDueAcrossYear() =>
        Assert.Equal(new DateTime(2028, 1, 20), SalesTaxDueDates.For(Rules, "ee-emta", new DateTime(2027, 12, 31), SalesTaxFrequency.Monthly));

    [Fact]
    public void RulesAreValid() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));

    [Fact]
    public void IsAnEuMember() => Assert.Equal("EU", Rules.MemberOf);

    [Fact(DisplayName = "VAT Directive art. 58: digital services to a consumer outside the EU are supplied where the consumer is, so no käibemaks is charged")]
    public void DigitalServices_ToACanadianConsumer_ChargeNoEstonianVat()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("EE", null, [Rules.Agencies[0].Id], "Canada", null, "digitalServices", new DateTime(2027, 3, 15), true);

        Assert.Equal("EE:none", choice.CodeId);
        Assert.True(choice.Unregistered);
    }
}
