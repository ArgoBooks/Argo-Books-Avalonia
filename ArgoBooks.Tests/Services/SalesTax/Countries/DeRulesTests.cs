using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class DeRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 10));

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("DE");

    private static readonly SalesTaxRulesService Service = SalesTaxTestRules.Service("DE");

    private static decimal Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date)!.Value;

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"DE has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Percent(p.PartId, date) / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        CodePartRule part = Assert.Single(code.Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static CompanyData German(string methodId = "regular", string? option = null) =>
        SalesTaxSchemesTests.Company("Germany", null, "EUR", SalesTaxSchemesTests.Registration("DE", "de-fa", methodId, option!));

    private static TaxCodeChooser Chooser(CompanyData data) => new(data, new TaxCodeCatalog(data, Service), Service);

    private static string Customer(CompanyData data, string country, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    // UStG § 12 Abs. 1: 19 Prozent der Bemessungsgrundlage, so 100.00 net carries 19.00.
    [Fact]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("de-fa", Rules.Part(Assert.Single(code.Parts).PartId)!.AgencyId);
        Assert.Equal(19.00m, Tax("standard", 100.00m, SaleDate));
    }

    // PAngV § 3 Abs. 1: consumer prices are totals with VAT, so 119.00 at 19% holds 100.00 and 19.00.
    [Fact]
    public void PricesIncludeTax_119HoldsNineteen()
    {
        Assert.True(Rules.PricesIncludeTax);
        ResolvedTaxCode code = new TaxCodeCatalog(new CompanyData(), Service).Resolve("DE:standard", SaleDate)!;

        RecordedTaxPart part = Assert.Single(TaxPartMath.Compute(code, 119.00m, amountIncludesTax: true));

        Assert.Equal(19.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
    }

    // UStG § 12 Abs. 2: sieben Prozent for Anlage 2 goods (Nr. 1), transport (Nr. 10), accommodation (Nr. 11) and restaurant food (Nr. 15).
    [Theory]
    [InlineData("reduced", null)]
    [InlineData("groceries", "groceries")]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("medical-aids", "medicalDevices")]
    [InlineData("passenger-transport", "passengerTransport")]
    [InlineData("accommodation", "accommodation")]
    [InlineData("restaurant-food", "restaurantMeals")]
    public void ReducedRate_SevenPercent(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Equal(7.00m, Tax(codeId, 100.00m, SaleDate));
    }

    // Anlage 2 has no medicines, children's clothing, alcohol or digital services, so they stay at the § 12 Abs. 1 rate.
    [Theory]
    [InlineData("medicine")]
    [InlineData("childrensClothing")]
    [InlineData("alcohol")]
    [InlineData("digitalServices")]
    public void KindsAtStandardRate_HaveNoOwnCode(string productKind)
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == productKind);
    }

    // UStG § 12 Abs. 3 Nr. 1: solar panels "auf 0 Prozent".
    [Fact]
    public void SolarPanels_ZeroRate()
    {
        TaxCodeRule code = Rules.Code("solar")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
    }

    // UStG § 4 Nr. 8 a, 9 a, 10 a, 12 a, 14 a and 21 a.
    [Theory]
    [InlineData("exempt", null)]
    [InlineData("financial-services", "financialServices")]
    [InlineData("land", "land")]
    [InlineData("insurance", "insurance")]
    [InlineData("residential-rent", "residentialRent")]
    [InlineData("healthcare", "healthcare")]
    [InlineData("education", "education")]
    public void Exempt(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
        Assert.NotNull(code.InvoiceNote);
    }

    // UStG § 4 Nr. 1 a and b keep the input claim (§ 15 Abs. 3), and § 14 Abs. 4 Nr. 8 asks the invoice to name the exemption.
    [Theory]
    [InlineData("export", "Steuerfreie Ausfuhrlieferung (§ 4 Nr. 1 Buchstabe a UStG)")]
    [InlineData("eu-supply", "Steuerfreie innergemeinschaftliche Lieferung (§ 4 Nr. 1 Buchstabe b UStG)")]
    public void ExportAndEuSupply_ZeroRatedWithNote(string codeId, string note)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Equal(note, code.InvoiceNote);
    }

    // UStDV § 34a Nr. 5: a § 19 small business invoice says the small business exemption applies.
    [Fact]
    public void SmallBusinessCode_NamesTheExemption()
    {
        TaxCodeRule code = Rules.Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Equal("Steuerbefreiung für Kleinunternehmer (§ 19 UStG)", code.InvoiceNote);
    }

    // UStG § 15 Abs. 1a Satz 2: business meals stay fully claimable, so meals and entertainment keep the standard code.
    [Fact]
    public void Meals_FullyClaimable()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "meals" or "entertainment");
        Assert.Equal(1m, Share("standard"));
        Assert.Equal(1m, Share("reduced"));
    }

    // UStG § 15 Abs. 1a with EStG § 4 Abs. 5 Satz 1 Nr. 1: gifts above 50 Euro a recipient a year are not claimable.
    [Fact]
    public void GiftsAboveFifty_NotClaimable()
    {
        TaxCodeRule code = Rules.Code("gifts-over-50")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0m, Share("gifts-over-50"));
        Assert.Equal(19.00m, Tax("gifts-over-50", 100.00m, SaleDate));
    }

    // UStG § 13b Abs. 2 Nr. 1 and Abs. 5: the business buyer owes 19% on a foreign supplier's 1,000.00 service, and claims it back under § 15 Abs. 1 Nr. 4.
    [Fact]
    public void ReverseCharge_PurchaseOfForeignService()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;
        ResolvedTaxCode resolved = new TaxCodeCatalog(new CompanyData(), Service).Resolve("DE:reverse-charge-purchase", SaleDate)!;

        RecordedTaxPart part = Assert.Single(TaxPartMath.Compute(resolved, 1000.00m, amountIncludesTax: true));

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.True(part.ReverseCharge);
        Assert.Equal(190.00m, part.Amount);
        Assert.Equal(1m, Share("reverse-charge-purchase"));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    // UStG § 14a Abs. 1 and 5: the invoice reads "Steuerschuldnerschaft des Leistungsempfängers".
    [Fact]
    public void ReverseCharge_SaleNote()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.False(code.ForPurchases);
        Assert.Empty(code.Parts);
        Assert.Equal("Steuerschuldnerschaft des Leistungsempfängers", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // BGBl. 2025 I Nr. 363 Art. 4 and Art. 12 Abs. 2: restaurant food at 7% from 2026-01-01; Drucksache 21/1974 p. 35: the standard rate since 2024-01-01.
    [Fact]
    public void RestaurantFood_RateChangeOn2026_01_01()
    {
        Assert.Equal(19m, Percent("de-vat-restaurant", new DateTime(2025, 12, 31)));
        Assert.Equal(7m, Percent("de-vat-restaurant", new DateTime(2026, 1, 1)));
        Assert.Equal(19.00m, Tax("restaurant-food", 100.00m, new DateTime(2025, 12, 31)));
        Assert.Equal(7.00m, Tax("restaurant-food", 100.00m, new DateTime(2026, 1, 1)));
    }

    // UStG § 28 Abs. 1 and 2: 16% and 5% from 2020-07-01 to 2020-12-31.
    [Fact]
    public void TemporaryRates2020()
    {
        Assert.Equal(16m, Percent("de-vat", new DateTime(2020, 12, 31)));
        Assert.Equal(19m, Percent("de-vat", new DateTime(2021, 1, 1)));
        Assert.Equal(5m, Percent("de-vat-reduced", new DateTime(2020, 12, 31)));
        Assert.Equal(7m, Percent("de-vat-reduced", new DateTime(2021, 1, 1)));
    }

    // JStG 2024 Art. 25 Nr. 21 with Art. 56 Abs. 7: the farm flat rate goes from 8.4% to 7.8% on 2025-01-01.
    [Fact]
    public void FarmFlatRate_ChangeOn2025_01_01()
    {
        Assert.Equal(8.4m, Percent("de-vat-farm", new DateTime(2024, 12, 31)));
        Assert.Equal(7.8m, Percent("de-vat-farm", new DateTime(2025, 1, 1)));
        Assert.Equal(5.5m, Percent("de-vat-forestry", new DateTime(2025, 1, 1)));
    }

    // UStG § 18 Abs. 1: by the 10th day after each period; AO § 149 Abs. 2: the annual return seven months after the year end; AO § 108 Abs. 3: a Saturday moves to Monday.
    [Fact]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 10), SalesTaxDueDates.For(Rules, "de-fa", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 3, 10), SalesTaxDueDates.For(Rules, "de-fa", new DateTime(2027, 2, 28), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 12), SalesTaxDueDates.For(Rules, "de-fa", new DateTime(2027, 3, 31), SalesTaxFrequency.Quarterly));
        Assert.Equal(new DateTime(2027, 8, 2), SalesTaxDueDates.For(Rules, "de-fa", new DateTime(2026, 12, 31), SalesTaxFrequency.Yearly));
    }

    // UStG § 18 Abs. 2 Satz 1: the calendar quarter is the usual period.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("de-fa")!;

        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly }, agency.Frequencies);
        Assert.Equal(new[] { "regular", "nonprofit", "farm", "small-business" }, agency.FilingMethods);
    }

    // UStG § 20 Satz 1 Nr. 1: cash basis on application up to 800,000 Euro of last year's turnover.
    [Fact]
    public void CashBasisAllowed()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // UStG § 23a Abs. 1: input tax is 7% of the taxable net sales; by hand, 1,000.00 at 19% owes 190.00 - 70.00 = 120.00.
    [Fact]
    public void NonProfitFlatRate_StandardSale_UStG23a()
    {
        CompanyData data = German("nonprofit", "nonprofit");
        SalesTaxSchemesTests.Sale(data, Service, "DE:standard", 1000.00m, SaleDate, "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(120.00m, amounts.Owed);
        Assert.Equal(70.00m, amounts.Kept);
    }

    // UStG § 23a Abs. 1: by hand, 500.00 at 7% carries 35.00 and earns 7% of 500.00 = 35.00, so it owes nothing; with 1,000.00 at 19% the quarter owes 120.00.
    [Fact]
    public void NonProfitFlatRate_ReducedSale_UStG23a()
    {
        CompanyData data = German("nonprofit", "nonprofit");
        SalesTaxSchemesTests.Sale(data, Service, "DE:reduced", 500.00m, SaleDate, "EUR");
        SalesTaxSchemesTests.Sale(data, Service, "DE:standard", 1000.00m, SaleDate.AddDays(1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(120.00m, amounts.Owed);
        Assert.Equal(105.00m, amounts.Kept);
    }

    // UStG § 23a Abs. 1: each sale takes its own rate even when one rate is 95% of the quarter; by hand, 9,500.00 at 19% plus 500.00 at 7% is 1,805.00 + 35.00 less 7% of 10,000.00 = 1,140.00.
    [Fact]
    public void NonProfitFlatRate_NinetyFivePercentMix_UStG23a()
    {
        CompanyData data = German("nonprofit", "nonprofit");
        SalesTaxSchemesTests.Sale(data, Service, "DE:standard", 9500.00m, SaleDate, "EUR");
        SalesTaxSchemesTests.Sale(data, Service, "DE:reduced", 500.00m, SaleDate.AddDays(1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(1140.00m, amounts.Owed);
        Assert.Equal(700.00m, amounts.Kept);
    }

    // UStG § 23a: the scheme's conditions.
    [Fact]
    public void NonProfitFlatRate_Terms()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "nonprofit");

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxExcluded, method.Base);
        Assert.False(method.ClaimsCapitalPurchases);
        Assert.All(method.Rates, r => Assert.Equal(7m, r.UncappedCreditPercent));
        Assert.Contains("50,000", method.Rates[0].Name);
    }

    // UStG § 24 Abs. 1 Satz 1 Nr. 3 and Satz 3: by hand, 1,000.00 of farm produce carries 78.00 and the same 78.00 of input tax, so nothing is owed.
    [Fact]
    public void FarmFlatRate_FarmSale_UStG24()
    {
        CompanyData data = German("farm", "farm");
        SalesTaxSchemesTests.Sale(data, Service, "DE:farm", 1000.00m, SaleDate, "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(0.00m, amounts.Owed);
        Assert.Equal(78.00m, amounts.Kept);
    }

    // UStG § 24 Abs. 1 Satz 1 Nr. 1 to 3 and Satz 3: by hand, 200.00 of drinks at 19% is 38.00 less 7.8% of 200.00 = 15.60, so 22.40 is owed; 100.00 of timber at 5.5% owes nothing.
    [Fact]
    public void FarmFlatRate_DrinksAndForestry_UStG24()
    {
        CompanyData data = German("farm", "farm");
        SalesTaxSchemesTests.Sale(data, Service, "DE:standard", 200.00m, SaleDate, "EUR");
        SalesTaxSchemesTests.Sale(data, Service, "DE:forestry", 100.00m, SaleDate.AddDays(1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(22.40m, amounts.Owed);
        Assert.Equal(21.10m, amounts.Kept);
    }

    // UStG § 24 Abs. 1 Satz 1 Nr. 2 and Satz 3: each sale takes its own row even when produce is 95% of the quarter; by hand, 500.00 of drinks is 95.00 less 7.8% of 500.00 = 56.00, and the 9,500.00 of produce owes nothing.
    [Fact]
    public void FarmFlatRate_NinetyFivePercentMix_UStG24()
    {
        CompanyData data = German("farm", "farm");
        SalesTaxSchemesTests.Sale(data, Service, "DE:farm", 9500.00m, SaleDate, "EUR");
        SalesTaxSchemesTests.Sale(data, Service, "DE:standard", 500.00m, SaleDate.AddDays(1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, data.Settings.Company.SalesTaxRegistrations[0], Q1, rules: Service);

        Assert.Equal(56.00m, amounts.Owed);
        Assert.Equal(780.00m, amounts.Kept);
    }

    // UStG § 3a Abs. 1 and § 12 Abs. 1: a sale to a customer in Germany carries German VAT.
    [Fact]
    public void Place_HomeSale()
    {
        CompanyData data = German();

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, Customer(data, "Germany"), null, false));

        Assert.Equal("DE:standard", choice.CodeId);
        Assert.Equal("DE", choice.Place.Country);
        Assert.Equal("de-fa", choice.OwedToAgencyId);
    }

    [Fact]
    public void Place_HomeSaleOfGroceries()
    {
        CompanyData data = German();
        data.Products.Add(new Product { Id = "prd-1", Name = "Brot", TaxKind = "groceries" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, Customer(data, "Germany"), "prd-1", false));

        Assert.Equal("DE:groceries", choice.CodeId);
    }

    // UStG § 4 Nr. 1 a with § 6: goods sent to a customer outside the EU are a tax-free export.
    [Fact]
    public void Place_Export()
    {
        CompanyData data = German();

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, Customer(data, "United States"), null, false));

        Assert.Equal("DE:export", choice.CodeId);
    }

    // UStG § 3a Abs. 1: a service to a consumer abroad is supplied where the business is, so it carries German VAT.
    [Fact]
    public void Place_ConsumerAbroad_Service()
    {
        CompanyData data = German();
        SalesTaxRulesService every = SalesTaxTestRules.Every();

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, every), every)
            .ForSale(new SaleContext(SaleDate, Customer(data, "United States"), null, true));

        Assert.Equal("DE:standard", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("US", choice.Place.Country);
    }

    // UStG § 3a Abs. 2 and § 14a Abs. 1: a service to a business in another member country is taxed there, with the reverse charge note.
    [Theory]
    [InlineData("France", "FR123456789")]
    [InlineData("United States", "12-3456789")]
    public void Place_BusinessAbroad_Service(string country, string taxNumber)
    {
        CompanyData data = German();

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, Customer(data, country, taxNumber), null, true));

        Assert.Equal("DE:reverse-charge-sale", choice.CodeId);
    }

    // UStG § 13b Abs. 2 Nr. 1 and Abs. 5: a service bought from a supplier abroad is reverse charged.
    [Fact]
    public void Place_ServiceBoughtFromAbroad()
    {
        CompanyData data = German();
        data.Suppliers.Add(new Supplier { Id = "sup-1", Address = new Address { Country = "United States" } });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, "sup-1", null, null, true));

        Assert.Equal("DE:reverse-charge-purchase", choice.CodeId);
    }

    // UStG § 3a Abs. 2 and 5, § 3c and § 13b Abs. 5: what a seller based abroad owes in Germany.
    [Fact]
    public void ForeignSellers()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    // UStG § 19 Abs. 1: 25,000 Euro last calendar year (and 100,000 Euro this year) for a business based in Germany.
    [Fact]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("de-fa", threshold.AgencyId);
        Assert.Null(threshold.Region);
        Assert.Equal(25000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("100,000", threshold.Text);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal("EUR", Rules.Currency);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }
}
