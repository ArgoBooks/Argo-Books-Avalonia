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
public class ItRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IT");

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"IT has no code {id}.");

    private static decimal Tax(string codeId, decimal amount, DateTime? date = null)
    {
        TaxCodeRule code = Code(codeId);
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date ?? SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(TaxCodeRule code, string partId) =>
        code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "it-ade", periodEnd, frequency);

    private static TaxRegistration Home() =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = "IT", AgencyId = "it-ade", IsHome = true };

    private static (CompanyData Data, TaxCodeChooser Chooser) Italian()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Italy";
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Company.SalesTaxRegistrations.Add(Home());
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IT", "DE");
        return (data, new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules));
    }

    private static string AddCustomer(CompanyData data, string country, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    // TU IVA art. 34 c.1 (DPR 633 art. 16 c.1): 22% of 100.00.
    [Fact]
    public void StandardSale()
    {
        TaxCodeRule code = Code("standard");

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("it-ade", Rules.Part(Assert.Single(code.Parts).PartId)!.AgencyId);
        Assert.Equal(22.00m, Tax("standard", 100.00m));
    }

    // TU IVA art. 34 c.2 (DPR 633 art. 16 c.2): the 10%, 5% and 4% rates of Tabella A parts IV, III and II.
    [Theory]
    [InlineData("reduced-10", "10.00")]
    [InlineData("reduced-5", "5.00")]
    [InlineData("reduced-4", "4.00")]
    public void ReducedRates(string codeId, string tax)
    {
        Assert.Equal(TaxTreatment.Reduced, Code(codeId).Treatment);
        Assert.Equal(decimal.Parse(tax, System.Globalization.CultureInfo.InvariantCulture), Tax(codeId, 100.00m));
    }

    // Tabella A: books and newspapers parte II n.16 (4%); medicines n.97, accommodation n.101, food and drink served n.102, passenger transport n.112 of parte IV (10%).
    [Theory]
    [InlineData("books", "8.00")]
    [InlineData("newspapers", "8.00")]
    [InlineData("medicine", "20.00")]
    [InlineData("accommodation", "20.00")]
    [InlineData("restaurantMeals", "20.00")]
    [InlineData("passengerTransport", "20.00")]
    public void ProductKinds_ReducedRates(string kind, string taxOn200)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind && c.ForSales);

        Assert.Equal(decimal.Parse(taxOn200, System.Globalization.CultureInfo.InvariantCulture), Tax(code.Id, 200.00m));
    }

    // TU IVA art. 37 c.1 letters a, b, v, t, h (DPR 633 art. 10); TU art. 72 asks for "operazione esente" on the invoice.
    [Theory]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal("operazione esente", code.InvoiceNote);
    }

    [Fact]
    public void ExemptAndNonTaxableCodes()
    {
        Assert.Equal(TaxTreatment.Exempt, Code("exempt").Treatment);
        Assert.Equal("operazione esente", Code("exempt").InvoiceNote);

        // TU IVA art. 45 exports are "non imponibili"; art. 72 asks for "operazione non imponibile".
        TaxCodeRule export = Code("export");
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Equal("operazione non imponibile", export.InvoiceNote);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    // TU IVA art. 58 c.1 c) and d): a car not used only in the business, and its fuel, are 40% claimable; 2,200.00 IVA on a 10,000.00 car gives 880.00.
    [Theory]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void Vehicles_FortyPercentClaimable(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0.4m, Share(code, "it-iva"));
        Assert.Equal(880.00m, Math.Round(Tax(code.Id, 10000.00m) * Share(code, "it-iva"), 2, MidpointRounding.AwayFromZero));
    }

    // TU IVA art. 58 c.1 g) entertainment ("spese di rappresentanza") and gifts over EUR 50; e) passenger transport, at 10% (Tabella A parte IV n.112).
    [Theory]
    [InlineData("entertainment", "it-iva")]
    [InlineData("gifts", "it-iva")]
    [InlineData("travel", "it-iva-10")]
    public void NotClaimablePurchaseKinds(string kind, string partId)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Share(code, partId));
    }

    // Restaurant meals are in no letter of TU IVA art. 58, so the 10% (Tabella A parte IV n.102) is claimed in full.
    [Fact]
    public void Meals_TenPercentFullyClaimable()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "meals");

        Assert.Equal("it-iva-10", Assert.Single(code.Parts).PartId);
        Assert.Equal(1m, Share(code, "it-iva-10"));
    }

    // TU IVA art. 64 c.2: the Italian business customer accounts for IVA on a service from a supplier abroad; 1,000.00 at 22% is 220.00.
    [Fact]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Code(Rules.PlaceOfSupply.ImportedServicesCode!);

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(220.00m, Tax(code.Id, 1000.00m));

        (CompanyData data, TaxCodeChooser chooser) = Italian();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "United States" } };
        data.Suppliers.Add(supplier);
        Assert.Equal("IT:" + code.Id, chooser.ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true)).CodeId);
    }

    // TU IVA art. 72: "inversione contabile" for a business liable in another EU state, "operazione non soggetta" for a supply outside the EU.
    [Fact]
    public void ServicesToBusinessesAbroad_InvoiceNotes()
    {
        TaxCodeRule eu = Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!);
        Assert.Equal("inversione contabile", eu.InvoiceNote);
        Assert.False(eu.ForPurchases);
        Assert.Empty(eu.Parts);

        Assert.Equal("operazione non soggetta", Code("non-eu-business-services").InvoiceNote);
    }

    // TU IVA art. 64 c.5 and c.6 a) and c): construction subcontracting and building services are invoiced without IVA marked "inversione contabile" and the buyer accounts for it.
    [Fact]
    public void DomesticReverseCharge_Construction()
    {
        TaxCodeRule sale = Code("construction-reverse-charge-sale");
        Assert.Equal("inversione contabile", sale.InvoiceNote);
        Assert.False(sale.ForPurchases);

        TaxCodeRule purchase = Code("construction-reverse-charge-purchase");
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(220.00m, Tax(purchase.Id, 1000.00m));
        Assert.Equal(100.00m, Tax("construction-reverse-charge-purchase-10", 1000.00m));
    }

    // DL 98/2011 art. 40 c.1-ter: 21% becomes 22% from 1 October 2013.
    [Fact]
    public void RateChange_TwentyOneToTwentyTwo()
    {
        TaxPartRule iva = Rules.Part("it-iva")!;

        Assert.Equal(21m, iva.PercentOn(new DateTime(2013, 9, 30)));
        Assert.Equal(22m, iva.PercentOn(new DateTime(2013, 10, 1)));
        Assert.Equal(21.00m, Tax("standard", 100.00m, new DateTime(2013, 9, 30)));
        Assert.Equal(22.00m, Tax("standard", 100.00m, new DateTime(2013, 10, 1)));
    }

    // DPR 100/1998 art. 1: by the 16th of the next month; TU versamenti art. 11: payments due 1 to 20 August may be made by the 20th.
    [Fact]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 2, 16), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 9, 16), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 8, 31)));
        Assert.Equal(new DateTime(2027, 12, 16), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 11, 30)));
        Assert.Equal(new DateTime(2027, 8, 20), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 7, 31)));
    }

    // DPR 542/1999 art. 7: the 16th of the second month after the first three quarters, the fourth by 16 March; August payments by the 20th.
    [Fact]
    public void DueDates_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 3, 16), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 8, 20), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 11, 16), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
    }

    [Fact]
    public void Agency_FrequenciesAndCashBasis()
    {
        TaxAgencyRule agency = Rules.Agency("it-ade")!;

        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly }, agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("EUR", agency.Currency);

        // TU IVA art. 132: IVA per cassa for businesses up to EUR 2 million, by option.
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // IVA 2026 instructions p.36 (rigo VF71) and p.69-70: agriturismo, connected agricultural services, enoturismo and oleoturismo deduct 50% of the output IVA.
    [Fact]
    public void FlatRateDeduction_Rates()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "forfait-50");

        Assert.Equal(FilingMethodKind.DeemedPurchaseShare, method.Kind);
        Assert.Equal(FilingMethodRule.Tax, method.Base);
        Assert.Equal(new[] { "agricultural-services", "agriturismo", "enoturismo", "oleoturismo" }, method.Rates.Select(r => r.Option).Order());
        Assert.All(method.Rates, r => Assert.Equal(50m, r.Percent));
        Assert.Contains("forfait-50", Rules.Agency("it-ade")!.FilingMethods);
    }

    private static decimal SchemeOwed(string option, string codeId, decimal amount)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IT", "DE");
        TaxRegistration reg = SalesTaxSchemesTests.Registration("IT", "it-ade", "forfait-50", option);
        CompanyData data = SalesTaxSchemesTests.Company("Italy", null, "EUR", reg);
        SalesTaxSchemesTests.Sale(data, rules, codeId, amount, SaleDate, "EUR");
        var q1 = new SalesTaxPeriods.Period(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), null);
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, q1, rules: rules);
        // The worked examples stop before the 1% interest a quarterly payment adds.
        return amounts.Owed - amounts.Interest;
    }

    [Fact(DisplayName = "IT agriturismo: 1,000.00 at 10% is 100.00 IVA, half deducted, 50.00 owed (L. 413/1991 art. 5 c.2; IVA 2026 instructions p.69)")]
    public void FlatRateDeduction_Agriturismo() => Assert.Equal(50.00m, SchemeOwed("agriturismo", "IT:reduced-10", 1000.00m));

    [Fact(DisplayName = "IT connected agricultural services: 2,500.00 at 22% is 550.00 IVA, half deducted, 275.00 owed (TU IVA art. 135 c.1; IVA 2026 instructions p.70)")]
    public void FlatRateDeduction_AgriculturalServices() => Assert.Equal(275.00m, SchemeOwed("agricultural-services", "IT:standard", 2500.00m));

    [Fact(DisplayName = "IT enoturismo: 80.00 at 22% is 17.60 IVA, half deducted, 8.80 owed (L. 205/2017 c.502-505; IVA 2026 instructions p.70)")]
    public void FlatRateDeduction_Enoturismo() => Assert.Equal(8.80m, SchemeOwed("enoturismo", "IT:standard", 80.00m));

    [Fact]
    public void PlaceOfSupply_HomeSale()
    {
        (CompanyData data, TaxCodeChooser chooser) = Italian();
        string customer = AddCustomer(data, "Italy");

        TaxChoice choice = chooser.ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("IT:standard", choice.CodeId);
        Assert.Equal("IT", choice.Place.Country);
        Assert.Equal("it-ade", choice.OwedToAgencyId);
    }

    // TU IVA art. 45: goods shipped outside the EU are a non-taxable export.
    [Fact]
    public void PlaceOfSupply_ExportOfGoods()
    {
        (CompanyData data, TaxCodeChooser chooser) = Italian();
        string customer = AddCustomer(data, "United States");

        Assert.Equal("IT:export", chooser.ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    // TU IVA art. 17 c.1 b): a service to a consumer is taxed where the supplier is established, so a US consumer pays Italian IVA.
    [Fact]
    public void PlaceOfSupply_ServiceToConsumerAbroad()
    {
        (CompanyData data, _) = Italian();
        string customer = AddCustomer(data, "United States");
        SalesTaxRulesService rules = SalesTaxTestRules.Every();

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("IT:standard", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("US", choice.Place.Country);
    }

    // TU IVA art. 17 c.1 a): a service to a business is taxed where the business is, so the invoice carries "inversione contabile".
    [Fact]
    public void PlaceOfSupply_ServiceToBusinessAbroad()
    {
        (CompanyData data, TaxCodeChooser chooser) = Italian();
        string customer = AddCustomer(data, "Germany", "DE123456789");

        Assert.Equal("IT:" + Rules.PlaceOfSupply.BusinessServicesAbroadCode, chooser.ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    // TU IVA art. 72 c.1 b): a service placed outside the EU carries "operazione non soggetta", not "inversione contabile".
    [Fact]
    public void PlaceOfSupply_ServiceToBusinessOutsideEu()
    {
        (CompanyData data, TaxCodeChooser chooser) = Italian();
        string us = AddCustomer(data, "United States", "12-3456789");
        string de = AddCustomer(data, "Germany", "DE123456789");

        Assert.Equal("non-eu-business-services", Rules.PlaceOfSupply.BusinessServicesOutsideBlocCode);
        Assert.Equal("IT:non-eu-business-services", chooser.ForSale(new SaleContext(SaleDate, us, null, true)).CodeId);
        Assert.Equal("IT:eu-business-services", chooser.ForSale(new SaleContext(SaleDate, de, null, true)).CodeId);
        Assert.Equal("operazione non soggetta", Code("non-eu-business-services").InvoiceNote);
    }

    [Fact]
    public void PlaceOfSupplyRules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);

        // TU IVA arts. 6, 17 and 23: distance sales of goods and digital services to Italian consumers owe Italian IVA; business customers reverse charge.
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    // D.Lgs. 117/2026 art. 232 c.1 a) and L. 190/2014 c.54: the flat-rate regime for individuals up to EUR 85,000 of last year's sales.
    [Fact]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("it-ade", threshold.AgencyId);
        Assert.Equal(85000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact]
    public void Country()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        // D.Lgs. 206/2005 art. 13 c.1 a): the selling price shown to consumers includes IVA.
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
