using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class PtRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("PT");

    private static decimal Tax(string partId, decimal amount, DateTime? on = null) =>
        Math.Round(amount * Rules.Part(partId)!.PercentOn(on ?? SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal Share(string codeId, string partId)
    {
        CodePartRule part = Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId);
        return part.ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("pt-at")!.Due.Single(d => d.Frequency == frequency);
        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == periodEnd.Month);
        int months = exception?.Months ?? rule.Months;
        int day = exception?.Day ?? rule.Day!.Value;
        return new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(months).AddDays(day - 1);
    }

    private static CompanyData PortugueseCompany()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Portugal";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = Guid.NewGuid().ToString("N"), Country = "PT", AgencyId = "pt-at", IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("PT");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static string AddCustomer(CompanyData data, string country, string? state = null, string? taxNumber = null)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1),
            Address = new Address { Country = country, State = state ?? string.Empty },
            TaxNumber = taxNumber
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static string? SaleCode(CompanyData data, string customer, bool isService) =>
        Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, isService)).CodeId;

    [Fact]
    public void FileIsAnEuMemberInEuros()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
    }

    [Fact]
    public void PricesIncludeTax()
    {
        // Decreto-Lei 138/90 art. 1 n.3 (original text) and the ASAE FAQ: the consumer price covers all taxes.
        Assert.True(Rules.PricesIncludeTax);
    }

    [Theory]
    [InlineData("standard", "pt-vat-standard", "100.00", "23.00")] // CIVA art. 18 n.1 c): 23%
    [InlineData("intermediate", "pt-vat-intermediate", "80.00", "10.40")] // art. 18 n.1 b): 13% of 80.00
    [InlineData("reduced", "pt-vat-reduced", "150.50", "9.03")] // art. 18 n.1 a): 6% of 150.50
    public void MainlandSale(string codeId, string partId, string amount, string expected)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(partId, part.PartId);
        Assert.Equal("pt-at", Rules.Part(partId)!.AgencyId);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Tax(partId, decimal.Parse(amount, CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("standard-az", "pt-vat-az-standard", "100.00", "16.00")] // Oficio Circulado 25045/2024 annex: Azores 16%
    [InlineData("intermediate-az", "pt-vat-az-intermediate", "200.00", "18.00")] // 9% of 200.00
    [InlineData("reduced-az", "pt-vat-az-reduced", "50.00", "2.00")] // 4% of 50.00
    [InlineData("standard-ma", "pt-vat-ma-standard", "100.00", "22.00")] // annex: Madeira 22%
    [InlineData("intermediate-ma", "pt-vat-ma-intermediate", "200.00", "24.00")] // 12% of 200.00
    [InlineData("reduced-ma", "pt-vat-ma-reduced", "50.00", "2.00")] // 4% of 50.00 from 2024-10-01
    public void AutonomousRegionSale(string codeId, string partId, string amount, string expected)
    {
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Tax(partId, decimal.Parse(amount, CultureInfo.InvariantCulture)));
        Assert.Equal(Rules.Code(codeId)!.Parts.Single().PartId, partId);
    }

    [Fact]
    public void RegionalDefaults()
    {
        Assert.Equal("standard-az", Rules.Codes.Single(c => c.IsDefault && c.Region == "Azores").Id);
        Assert.Equal("standard-ma", Rules.Codes.Single(c => c.IsDefault && c.Region == "Madeira").Id);
        Assert.Equal("standard", Rules.Codes.Single(c => c.IsDefault && c.Region == null).Id);
    }

    [Fact]
    public void MadeiraReducedRate_FellFromFiveToFourOnOctober1_2024()
    {
        // Oficio Circulado 25045/2024 item 2: 4% from 2024-10-01; the earlier wording of art. 18 n.3 b) gave 5%.
        TaxPartRule reduced = Rules.Part("pt-vat-ma-reduced")!;

        Assert.Equal(5m, reduced.PercentOn(new DateTime(2024, 9, 30)));
        Assert.Equal(4m, reduced.PercentOn(new DateTime(2024, 10, 1)));
    }

    [Fact]
    public void AzoresRates_From1July2021()
    {
        // Despacho 194/2021-XXII: 4%, 9% and 16% from 1 July 2021.
        Assert.Equal(16m, Rules.Part("pt-vat-az-standard")!.PercentOn(new DateTime(2021, 7, 1)));
        Assert.Equal(9m, Rules.Part("pt-vat-az-intermediate")!.PercentOn(new DateTime(2021, 7, 1)));
        Assert.Equal(4m, Rules.Part("pt-vat-az-reduced")!.PercentOn(new DateTime(2021, 7, 1)));
    }

    [Theory]
    [InlineData("groceries", "groceries", "pt-vat-reduced")] // Lista I item 1 (food products)
    [InlineData("books", "books", "pt-vat-reduced")] // Lista I item 2.1
    [InlineData("newspapers", "newspapers", "pt-vat-reduced")] // Lista I item 2.1
    [InlineData("medicine", "medicine", "pt-vat-reduced")] // Lista I item 2.5
    [InlineData("medicalDevices", "medical-devices", "pt-vat-reduced")] // Lista I item 2.6
    [InlineData("passengerTransport", "passenger-transport", "pt-vat-reduced")] // Lista I item 2.14
    [InlineData("accommodation", "accommodation", "pt-vat-reduced")] // Lista I item 2.17
    [InlineData("restaurantMeals", "restaurant-meals", "pt-vat-intermediate")] // Lista II item 3.1
    public void ProductKindCodes(string kind, string codeId, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind && c.Region == null);

        Assert.Equal(codeId, code.Id);
        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
        Assert.True(code.ForSales);
    }

    [Theory]
    [InlineData("healthcare", "exempt-healthcare")] // art. 9 items 1 and 2
    [InlineData("education", "exempt-education")] // art. 9 item 9
    [InlineData("financialServices", "exempt-financial")] // art. 9 item 27
    [InlineData("insurance", "exempt-insurance")] // art. 9 item 28
    [InlineData("residentialRent", "exempt-rent")] // art. 9 item 29
    [InlineData("land", "exempt-property")] // art. 9 item 30
    public void ExemptKinds(string kind, string codeId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(codeId, code.Id);
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact]
    public void DigitalServicesAtStandardRate()
    {
        // Art. 18 n.7: electronic services take the 23% rate.
        Assert.Equal(TaxTreatment.Standard, Rules.Codes.Single(c => c.ProductKind == "digitalServices" && c.Region == null).Treatment);
        Assert.Equal("pt-vat-standard", Rules.Codes.Single(c => c.ProductKind == "digitalServices" && c.Region == null).Parts.Single().PartId);
    }

    [Theory]
    [InlineData("meals", "meals", "pt-vat-intermediate")] // art. 21 n.1 d): food and drink
    [InlineData("entertainment", "entertainment", "pt-vat-standard")] // art. 21 n.1 d) and e)
    [InlineData("vehicles", "vehicles", "pt-vat-standard")] // art. 21 n.1 a): passenger cars
    [InlineData("fuel", "fuel", "pt-vat-standard")] // art. 21 n.1 b): fuel other than diesel and gas
    [InlineData("travel", "travel", "pt-vat-reduced")] // art. 21 n.1 c) and d): business travel and lodging
    public void NotClaimablePurchaseKinds(string kind, string codeId, string partId)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(codeId, code.Id);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Share(codeId, partId));
        Assert.False(code.ForSales);
    }

    [Fact]
    public void Diesel_HalfClaimable()
    {
        // Art. 21 n.1 b): tax on diesel, LPG, natural gas and biofuels is deductible at 50%.
        TaxCodeRule code = Rules.Code("fuel-diesel")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0.5m, code.Parts.Single().ClaimableShare);
        Assert.Null(code.PurchaseKind);
    }

    [Fact]
    public void PlainPurchaseClaimsEverything()
    {
        Assert.Equal(1m, Rules.Part("pt-vat-standard")!.ClaimableShare);
        Assert.Null(Rules.Code("standard")!.Parts.Single().ClaimableShare);
    }

    [Fact]
    public void ReverseCharge_PurchaseAndSale()
    {
        TaxCodeRule purchase = Rules.Code("reverse-charge-purchase")!;
        TaxCodeRule sale = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal("pt-vat-standard", Assert.Single(purchase.Parts).PartId);
        Assert.False(purchase.ForSales);
        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Equal("IVA - autoliquidação", sale.InvoiceNote); // art. 36 n.13
    }

    [Fact(DisplayName = "Place of supply: goods and services sold at home (CIVA art. 6 n.1 and n.6)")]
    public void Place_HomeSale()
    {
        CompanyData data = PortugueseCompany();
        string customer = AddCustomer(data, "Portugal", "Lisboa");

        Assert.Equal("PT:standard", SaleCode(data, customer, false));
        Assert.Equal("PT:standard", SaleCode(data, customer, true));
    }

    [Fact(DisplayName = "Place of supply: goods to a customer outside the EU are a zero-rated export (CIVA art. 14 n.1 a)")]
    public void Place_Export()
    {
        CompanyData data = PortugueseCompany();
        string customer = AddCustomer(data, "United States", "Texas");

        Assert.Equal("PT:export", SaleCode(data, customer, false));
    }

    [Fact(DisplayName = "Place of supply: services to a business abroad are taxed where it is (CIVA art. 6 n.6 a)")]
    public void Place_BusinessAbroad()
    {
        CompanyData data = PortugueseCompany();
        string customer = AddCustomer(data, "France", "Paris", "FR12345678901");

        Assert.Equal("PT:reverse-charge-sale", SaleCode(data, customer, true));
    }

    [Fact(DisplayName = "Place of supply: services to a consumer abroad are taxed where the provider is (CIVA art. 6 n.6 b)")]
    public void Place_ConsumerAbroad()
    {
        CompanyData data = PortugueseCompany();
        string customer = AddCustomer(data, "United States", "Texas");

        Assert.Equal("PT:standard", SaleCode(data, customer, true));
    }

    [Fact(DisplayName = "Place of supply: goods from the mainland to the Azores or Madeira take that region's rate (CIVA art. 18 n.3, Oficio Circulado 25045)")]
    public void Place_MainlandToRegion()
    {
        CompanyData data = PortugueseCompany();
        string azores = AddCustomer(data, "Portugal", "Azores");
        string madeira = AddCustomer(data, "Portugal", "Madeira");

        Assert.Equal("PT:standard-az", SaleCode(data, azores, false));
        Assert.Equal("PT:standard-ma", SaleCode(data, madeira, false));
    }

    [Fact(DisplayName = "Place of supply: services to a consumer in a region are taxed at the provider's seat (CIVA art. 6 n.6 b)")]
    public void Place_ServiceToRegionConsumer()
    {
        CompanyData data = PortugueseCompany();
        string azores = AddCustomer(data, "Portugal", "Azores");

        Assert.Equal("PT:standard", SaleCode(data, azores, true));
    }

    [Fact(DisplayName = "Place of supply: services bought from abroad are self-assessed (CIVA art. 2 n.1 e)")]
    public void Place_ImportedServices()
    {
        CompanyData data = PortugueseCompany();
        data.Suppliers.Add(new Supplier { Id = "sup-1", Address = new Address { Country = "United States", State = "California" } });

        Assert.Equal("PT:reverse-charge-purchase", Chooser(data).ForPurchase(new PurchaseContext(SaleDate, "sup-1", null, null, true)).CodeId);
    }

    [Fact]
    public void PlaceOfSupplyRules()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal("reverse-charge-sale", place.BusinessServicesAbroadCode);
        Assert.Equal("reverse-charge-purchase", place.ImportedServicesCode);
    }

    [Fact]
    public void ForeignSellers()
    {
        // Art. 2 n.1 e) and g): the Portuguese business customer owes the tax on services and goods from sellers with no seat here.
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers!.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers.GoodsToConsumers);
    }

    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("pt-at")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency); // art. 41 n.1 b): quarterly below EUR 650,000
    }

    [Fact]
    public void DueDates_Monthly()
    {
        // Art. 41 n.1 a): the 20th of the 2nd month after the month.
        Assert.Equal(new DateTime(2027, 3, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 1, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 11, 30)));
        Assert.Equal(new DateTime(2028, 1, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 11, 30)));
    }

    [Fact]
    public void DueDates_Quarterly()
    {
        // Art. 41 n.1 b): the 20th of the 2nd month after the quarter.
        Assert.Equal(new DateTime(2027, 2, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 5, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 11, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
    }

    [Fact]
    public void DueDates_JuneAndSecondQuarterByDay20September()
    {
        // Art. 41 n.10: June and the second quarter are filed by 20 September.
        Assert.Equal(new DateTime(2027, 9, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 9, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
    }

    [Fact]
    public void NoOtherFrequencies()
    {
        Assert.DoesNotContain(Rules.Agency("pt-at")!.Due, d => d.Frequency is SalesTaxFrequency.Yearly or SalesTaxFrequency.HalfYearly);
    }

    [Fact]
    public void RegularMethodAllowsCashAccounting()
    {
        // DL 34/2025: cash VAT for sellers with turnover up to EUR 2,000,000 from 2025-07-01.
        FilingMethodRule method = Assert.Single(Rules.FilingMethods, m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.True(method.CashBasisAllowed);
        Assert.Equal(["regular", "small-business"], Rules.Agency("pt-at")!.FilingMethods);
    }

    [Fact]
    public void ExemptionThreshold()
    {
        // Art. 53 n.1: exempt while the previous calendar year's sales in Portugal did not pass EUR 15,000.
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("pt-at", threshold.AgencyId);
        Assert.Equal(15000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void SourcesAreListed()
    {
        Assert.NotEmpty(Rules.Sources);
        Assert.All(Rules.Sources, s => Assert.StartsWith("https://", s.Url));
    }

    [Fact]
    public void ReviewIsDue()
    {
        Assert.True(Rules.ReviewBy > Rules.CheckedOn);
        Assert.True(Rules.ReviewBy <= new DateTime(2027, 12, 21));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "CIVA art. 18 n.3 and Oficio Circulado 25045/2024: typed products sold in the Azores and Madeira take the islands' rates")]
    [InlineData("Azores", "restaurantMeals", "PT:restaurant-meals-az", "9")]
    [InlineData("Azores", "groceries", "PT:groceries-az", "4")]
    [InlineData("Azores", "digitalServices", "PT:digital-services-az", "16")]
    [InlineData("Madeira", "accommodation", "PT:accommodation-ma", "4")]
    [InlineData("Madeira", "restaurantMeals", "PT:restaurant-meals-ma", "12")]
    [InlineData("Madeira", "medicine", "PT:medicine-ma", "4")]
    public void IslandSale_OfAKind_TakesTheIslandRate(string island, string kind, string codeId, string percent)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("PT", null, ["pt-at"], "Portugal", island, kind, SaleDate);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, codeId[3..], SaleDate));
    }

    [Fact]
    public void MainlandSale_OfAKind_KeepsTheMainlandRate()
    {
        Assert.Equal("PT:restaurant-meals", SalesTaxTestRules.KindSale("PT", null, ["pt-at"], "Portugal", null, "restaurantMeals", SaleDate).CodeId);
    }
}
