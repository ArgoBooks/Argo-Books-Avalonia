using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value comes from momsloven (LBK nr 209 af 27/02/2024) and the skat.dk pages saved under "Sales tax sources/DK".
[Collection("ExchangeRateSingleton")]
public class DkRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("DK");

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"DK has no code {id}.");

    private static decimal Rate(string codeId, DateTime date) =>
        Code(codeId).Parts.Sum(p => Rules.Part(p.PartId)!.PercentOn(date)!.Value);

    private static decimal Tax(string codeId, decimal amount, DateTime? date = null) =>
        Math.Round(amount * Rate(codeId, date ?? SaleDate) / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "dk-skat", periodEnd, frequency);

    private static (CompanyData Data, TaxCodeChooser Chooser) Danish()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Denmark";
        data.Settings.Localization.Currency = "DKK";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = Guid.NewGuid().ToString("N"), Country = "DK", AgencyId = "dk-skat", IsHome = true });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("DK", "DE");
        return (data, new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules));
    }

    private static string AddCustomer(CompanyData data, string country, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    [Fact(DisplayName = "Standard sale, momsloven par 33: 25 percent of the tax base, 100.00 owes 25.00")]
    public void StandardSale_25Percent()
    {
        Assert.Equal(25.00m, Tax("standard", 100.00m));
        Assert.True(Code("standard").IsDefault);
        Assert.Equal(TaxTreatment.Standard, Code("standard").Treatment);
    }

    [Fact(DisplayName = "Rate history, Den juridiske vejledning D.A.9: 25 percent from 1 January 1992, nothing earlier in the file")]
    public void Rate_StartsOn1992_01_01()
    {
        TaxPartRule part = Rules.Part("dk-vat-25")!;

        Assert.Null(part.PercentOn(new DateTime(1991, 12, 31)));
        Assert.Equal(25m, part.PercentOn(new DateTime(1992, 1, 1)));
        Assert.Equal(25m, part.PercentOn(new DateTime(2028, 1, 1)));
    }

    [Fact(DisplayName = "EU purchase example, skat.dk 'Moms ved koeb af varer og ydelser i EU': 2,000 EUR at 7.5 is 15,000 kr, 25 percent is 3,750")]
    public void ReverseCharge_PeterShoesExample()
    {
        TaxCodeRule code = Code("reverse-charge-purchase");

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(3750.00m, Tax("reverse-charge-purchase", 15000.00m));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
    }

    [Fact]
    public void OnlyOneRate_NoReducedCodes()
    {
        // Den juridiske vejledning D.A.9: the rate is the same for all goods and services subject to VAT.
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.Reduced);
        Assert.Single(Rules.Parts);
    }

    [Fact]
    public void ZeroRated_ExportAndOtherZero()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Code("zero").Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Code("export").Treatment);
        Assert.False(Code("export").ForPurchases);
        Assert.Equal(TaxTreatment.Exempt, Code("exempt").Treatment);
        Assert.Equal(TaxTreatment.OutOfScope, Code("none").Treatment);
        Assert.Empty(Code("none").Parts);
    }

    [Theory(DisplayName = "Exempt product kinds, momsloven par 13 stk 1 and skat.dk 'Momsfrie ydelser'")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    [InlineData("passengerTransport")]
    public void ExemptProductKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Meals in a restaurant, momsloven par 42 stk 2: 25 percent of the VAT can be deducted")]
    public void Meals_QuarterOfTheVatIsClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "meals");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0.25m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(25.00m, Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Entertainment, momsloven par 42 stk 1 nr 5: no deduction")]
    public void Entertainment_NothingClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
    }

    [Fact(DisplayName = "Gifts, momsloven par 42 stk 1 nr 5: no deduction")]
    public void Gifts_NothingClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "gifts");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
    }

    [Fact(DisplayName = "Passenger car, momsloven par 42 stk 1 nr 6 and skat.dk 'Momsfradrag for koeretoejer': no deduction on purchase")]
    public void PassengerCarPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(0m, Assert.Single(code.Parts).ClaimableShare);
        Assert.Equal(25.00m, Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Sale to an EU business, skat.dk 'Moms ved salg i EU': no Danish VAT, the invoice says omvendt betalingspligt")]
    public void ReverseCharge_SaleToBusinessAbroad()
    {
        TaxCodeRule code = Code("reverse-charge-sale");

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("mvendt betalingspligt", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "Domestic reverse charge, momsloven par 46 stk 1 nr 4, 7 to 10: gold, scrap, mobile phones and similar, the buyer owes the VAT")]
    public void ReverseCharge_Domestic()
    {
        TaxCodeRule sale = Code("domestic-reverse-charge-sale");
        TaxCodeRule purchase = Code("domestic-reverse-charge-purchase");

        Assert.Equal(TaxTreatment.ZeroRated, sale.Treatment);
        Assert.False(sale.ForPurchases);
        Assert.Contains("mvendt betalingspligt", sale.InvoiceNote);
        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.False(purchase.ForSales);
        Assert.Equal(25.00m, Tax("domestic-reverse-charge-purchase", 100.00m));
    }

    [Fact(DisplayName = "Business outside the EU, skat.dk 'Moms ved salg uden for EU': services to a business outside the EU carry no Danish VAT")]
    public void ServicesToBusinessOutsideEu_HaveTheirOwnCode()
    {
        TaxCodeRule code = Code("non-eu-business-services");

        Assert.Equal(TaxTreatment.OutOfScope, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Empty(code.Parts);
        Assert.Equal("non-eu-business-services", Rules.PlaceOfSupply.BusinessServicesOutsideBlocCode);
    }

    [Fact]
    public void PlaceOfSupply_HomeSale()
    {
        // Momsloven par 14 and par 33: a sale in Denmark to a Danish customer carries 25 percent.
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        string customer = AddCustomer(data, "Denmark");

        TaxChoice choice = chooser.ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("DK:standard", choice.CodeId);
        Assert.Equal("DK", choice.Place.Country);
        Assert.Equal("dk-skat", choice.OwedToAgencyId);
    }

    [Fact(DisplayName = "Export of goods, skat.dk 'Moms ved salg uden for EU': no Danish VAT on goods exported out of the EU")]
    public void PlaceOfSupply_ExportOfGoods()
    {
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        string customer = AddCustomer(data, "United States");

        Assert.Equal("DK:export", chooser.ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Fact(DisplayName = "Service to a consumer outside the EU, skat.dk 'Salg til private uden for EU': 25 percent Danish VAT as a rule")]
    public void PlaceOfSupply_ServiceToConsumerAbroad()
    {
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        string customer = AddCustomer(data, "United States");

        Assert.Equal("DK:standard", chooser.ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Service to an EU business, skat.dk 'Moms ved salg i EU': reverse charge, no Danish VAT")]
    public void PlaceOfSupply_ServiceToEuBusiness()
    {
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        string customer = AddCustomer(data, "Germany", "DE123456789");

        Assert.Equal("DK:reverse-charge-sale", chooser.ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Service to a business outside the EU, skat.dk 'Moms ved salg uden for EU': no Danish VAT, its own code")]
    public void PlaceOfSupply_ServiceToNonEuBusiness()
    {
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        string customer = AddCustomer(data, "United States", "US-123");

        Assert.Equal("DK:non-eu-business-services", chooser.ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Imported service, skat.dk 'Moms ved koeb uden for EU': Danish VAT is owed by the buyer")]
    public void PlaceOfSupply_ImportedService()
    {
        (CompanyData data, TaxCodeChooser chooser) = Danish();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "United States" } };
        data.Suppliers.Add(supplier);

        Assert.Equal("DK:reverse-charge-purchase", chooser.ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true)).CodeId);
    }

    [Fact(DisplayName = "Place of supply, skat.dk 'Salg til private uden for EU': electronically delivered services are taxed where consumed")]
    public void PlaceOfSupplyRules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        PlaceException digital = Assert.Single(Rules.PlaceOfSupply.Exceptions);
        Assert.Equal("digitalServices", digital.ProductKind);
        Assert.Equal(PlaceOfSupplyRule.Customer, digital.Place);
    }

    [Fact(DisplayName = "Foreign sellers, momsloven par 46 stk 1 nr 3: a business buyer reverse charges services from abroad")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Consumer prices include VAT, markedsfoeringsloven par 12 a stk 1 nr 6 (Forbrugerombudsmanden)")]
    public void ConsumerPricesIncludeVat()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("DKK", Rules.Currency);
    }

    [Fact]
    public void IsAnEuMember() => Assert.Equal("EU", Rules.MemberOf);

    [Fact(DisplayName = "Registration threshold, momsloven par 48 stk 1 and skat.dk 'I gang med moms': 50,000 kr of taxable sales in a calendar year")]
    public void RegistrationThreshold_50000Kroner()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("dk-skat", threshold.AgencyId);
        Assert.Null(threshold.Region);
        Assert.Equal(50000m, threshold.Amount);
        Assert.Equal("DKK", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact(DisplayName = "Frequencies, momsloven par 57 stk 2 to 4 and skat.dk 'Frister': month, quarter or half year; cash basis is not offered")]
    public void Agency_FrequenciesAndNoCashBasis()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("dk-skat", agency.Id);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Theory(DisplayName = "Half-yearly due dates, skat.dk 'Frister' table 2027/28 (1 March and 1 September)")]
    [InlineData("2026-12-31", "2027-03-01")]
    [InlineData("2027-06-30", "2027-09-01")]
    [InlineData("2027-12-31", "2028-03-01")]
    public void HalfYearlyDueDates(string periodEnd, string due) =>
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.HalfYearly, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));

    [Theory(DisplayName = "Quarterly due dates, skat.dk 'Frister' table 2027/28 (1 March, 1 June, 1 September, 1 December)")]
    [InlineData("2026-09-30", "2026-12-01")]
    [InlineData("2026-12-31", "2027-03-01")]
    [InlineData("2027-03-31", "2027-06-01")]
    [InlineData("2027-06-30", "2027-09-01")]
    [InlineData("2027-09-30", "2027-12-01")]
    [InlineData("2027-12-31", "2028-03-01")]
    public void QuarterlyDueDates(string periodEnd, string due) =>
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Quarterly, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));

    [Theory(DisplayName = "Monthly due dates, momsloven par 57 stk 2 and skat.dk 'Frister' table 2027/28 (the 25th of the next month)")]
    [InlineData("2026-12-31", "2027-01-25")]
    [InlineData("2027-01-31", "2027-02-25")]
    [InlineData("2027-04-30", "2027-05-25")]
    [InlineData("2027-05-31", "2027-06-25")]
    [InlineData("2027-07-31", "2027-08-25")]
    [InlineData("2027-09-30", "2027-10-25")]
    [InlineData("2027-10-31", "2027-11-25")]
    public void MonthlyDueDates(string periodEnd, string due) =>
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(SalesTaxFrequency.Monthly, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));

    [Fact(DisplayName = "June return, momsloven par 57 stk 2: 1 month and 17 days after the period, so 17 August 2027")]
    public void MonthlyDueDate_JuneIs17August()
    {
        Assert.Equal(new DateTime(2027, 8, 17), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
    }

    [Fact]
    public void NoSimplifiedScheme()
    {
        // Momsloven has no flat-rate or small-business scheme, only the exemption under 50,000 kr (par 48).
        Assert.DoesNotContain(Rules.FilingMethods, m => m.Kind != FilingMethodKind.Regular);
    }

    [Fact]
    public void ReviewDate_IsWithinAYear()
    {
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }

    [Fact]
    public void ValidatorPasses() => Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
}
