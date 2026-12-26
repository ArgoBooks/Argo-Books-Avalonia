using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class AuRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("AU");

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount, DateTime? date = null)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"AU has no code {codeId}.");
        return code.Parts.Select(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            decimal tax = Math.Round(amount * part.PercentOn(date ?? SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
            return (part.Id, part.AgencyId, tax);
        }).ToList();
    }

    private static decimal Share(string codeId, string partId) =>
        Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "au-ato", periodEnd, frequency);

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Australia";
        data.Settings.Company.ProvinceState = "New South Wales";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-1", Country = "AU", AgencyId = "au-ato", Frequency = SalesTaxFrequency.Quarterly, YearStartMonth = 7, IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("AU");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country, State = state }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    [Theory(DisplayName = "GST Act s9-70: standard sale at 10%")]
    [InlineData("100.00", "10.00")]
    [InlineData("1234.56", "123.46")]
    [InlineData("0.05", "0.01")]
    public void StandardSale(string beforeTax, string expected)
    {
        var part = Assert.Single(Parts("gst", decimal.Parse(beforeTax, System.Globalization.CultureInfo.InvariantCulture)));

        Assert.Equal(("au-gst", "au-ato", decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture)), part);
    }

    [Fact(DisplayName = "GST Act s9-70 and s1-2(1): GST is 10% from the Act's start on 1 July 2000, with no rate the day before")]
    public void RateStartsOnTheActsCommencement()
    {
        TaxPartRule gst = Rules.Part("au-gst")!;

        Assert.Null(gst.PercentOn(new DateTime(2000, 6, 30)));
        Assert.Equal(10m, gst.PercentOn(new DateTime(2000, 7, 1)));
        Assert.Equal(10m, gst.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Fact]
    public void StandardCode_IsTheDefaultSalesCode()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault && c.ForSales);

        Assert.Equal("gst", code.Id);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Null(code.Region);
    }

    [Theory(DisplayName = "GST Act Div 38 GST-free supplies: s38-2 food, s38-7 medical services, s38-85 education courses")]
    [InlineData("groceries", "groceries")]
    [InlineData("health", "healthcare")]
    [InlineData("education", "education")]
    public void GstFreeKinds(string codeId, string productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(productKind, code.ProductKind);
    }

    [Theory(DisplayName = "GST Act Div 40 input taxed supplies: s40-5 financial supplies, s40-35 residential rent")]
    [InlineData("financial", "financialServices")]
    [InlineData("residential-rent", "residentialRent")]
    public void InputTaxedKinds(string codeId, string productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(productKind, code.ProductKind);
    }

    [Fact(DisplayName = "GST Act Div 38 and Div 40: general GST-free and input taxed codes carry no GST")]
    public void GstFreeAndInputTaxed()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("gst-free")!.Treatment);
        Assert.Empty(Rules.Code("gst-free")!.Parts);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("input-taxed")!.Treatment);
        Assert.Empty(Rules.Code("input-taxed")!.Parts);
    }

    [Fact(DisplayName = "GST Act s38-185 and s38-190: exports of goods and services are GST-free")]
    public void Export_IsGstFree()
    {
        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;

        Assert.Equal("export", export.Id);
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.Empty(export.Parts);
        Assert.False(export.ForPurchases);
    }

    // GST Act s69-5(3)(f) with ITAA 1997 s32-5 and s32-10: non-deductible entertainment, which includes food and drink such as business lunches, gives no GST credit.
    [Theory(DisplayName = "GST Act s69-5 and ITAA 1997 s32-10: entertainment and business meals give no GST credit")]
    [InlineData("meals-gst", "meals")]
    [InlineData("entertainment-gst", "entertainment")]
    public void EntertainmentPurchases_NotClaimable(string codeId, string purchaseKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(purchaseKind, code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal(0m, Share(codeId, "au-gst"));
        Assert.Equal(10.00m, Assert.Single(Parts(codeId, 100.00m)).Amount);
    }

    [Fact(DisplayName = "GST Act s84-10 and s84-12: reverse charged offshore supply, GST of 10% of the price owed by the recipient")]
    public void ReverseCharge_ImportedServices()
    {
        TaxCodeRule code = Rules.Code("reverse-charge")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(("au-gst", "au-ato", 25.00m), Assert.Single(Parts("reverse-charge", 250.00m)));
    }

    [Fact(DisplayName = "GST Act s84-5(1A): an offshore service bought solely for a creditable purpose is not reverse charged")]
    public void ImportedServices_DefaultCarriesNoGst()
    {
        TaxCodeRule imported = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.OutOfScope, imported.Treatment);
        Assert.Empty(imported.Parts);
        Assert.False(imported.ForSales);
    }

    [Fact(DisplayName = "GST Act s9-25(5)(d), s84-75 and s84-5: offshore sellers owe GST to Australian consumers, businesses reverse charge")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Theory(DisplayName = "GST Act s9-70: a home sale and a sale to another state both take GST at 10%")]
    [InlineData("New South Wales")]
    [InlineData("Victoria")]
    public void Sale_InAustralia_TakesGst(string state)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Australia", state);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("AU:gst", choice.CodeId);
        Assert.Equal("AU", choice.Place.Country);
        Assert.Equal("au-ato", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact(DisplayName = "GST Act s38-2: food sold in Australia is GST-free")]
    public void Sale_Groceries_GetsGstFreeFood()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Australia", "Victoria");
        data.Products.Add(new Product { Id = "prd-1", Name = "Bread", TaxKind = "groceries" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("AU:groceries", choice.CodeId);
    }

    [Fact(DisplayName = "GST Act s38-185 item 1: goods exported are GST-free")]
    public void Sale_GoodsAbroad_IsAnExport()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("AU:export", choice.CodeId);
        Assert.Equal("AU", choice.Place.Country);
    }

    [Theory(DisplayName = "GST Act s38-190 item 2: services to a non-resident outside Australia, business or consumer, are GST-free")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_ServicesAbroad_AreGstFree(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("AU:export", choice.CodeId);
    }

    [Fact(DisplayName = "GST Act s38-190 item 2(a): a supply directly connected with land in Australia is not GST-free to a buyer abroad")]
    public void Sale_LandToBuyerAbroad_StaysTaxedAtHome()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "");
        data.Products.Add(new Product { Id = "prd-1", Name = "Lot 4", TaxKind = "land" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("AU:gst", choice.CodeId);
        Assert.Equal("AU", choice.Place.Country);
    }

    [Fact(DisplayName = "GST Act s84-5(1A): a service bought from abroad defaults to no GST")]
    public void Purchase_ServiceFromAbroad()
    {
        CompanyData data = Company();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "Zedland" } };
        data.Suppliers.Add(supplier);

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true));

        Assert.Equal("AU:imported-services", choice.CodeId);
    }

    [Fact(DisplayName = "GST Act s27-5, s27-10, s27-15 and s151-40: quarterly by default, monthly by choice or above A$20 million, annual by election, years from 1 July")]
    public void Agency()
    {
        TaxAgencyRule ato = Rules.Agency("au-ato")!;

        Assert.Equal("AUD", ato.Currency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], ato.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, ato.DefaultFrequency);
        Assert.Equal(7, ato.DefaultYearStartMonth);
        Assert.Equal(["regular"], ato.FilingMethods);
    }

    [Theory(DisplayName = "GST Act s31-8(1) table: quarterly returns due 28 October, 28 February, 28 April and 28 July, or the Monday after when that is a weekend (ATO due dates page)")]
    [InlineData("2027-09-30", "2027-10-28")]
    [InlineData("2027-12-31", "2028-02-28")]
    [InlineData("2026-12-31", "2027-03-01")]
    [InlineData("2027-03-31", "2027-04-28")]
    [InlineData("2027-06-30", "2027-07-28")]
    [InlineData("2024-06-30", "2024-07-29")]
    [InlineData("2024-12-31", "2025-02-28")]
    public void DueDates_Quarterly(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Quarterly, DateTime.Parse(periodEnd)));
    }

    [Theory(DisplayName = "GST Act s31-10(1): monthly returns due the 21st of the next month, or the Monday after when that is a weekend")]
    [InlineData("2027-01-31", "2027-02-22")]
    [InlineData("2027-11-30", "2027-12-21")]
    [InlineData("2027-12-31", "2028-01-21")]
    [InlineData("2024-05-31", "2024-06-21")]
    public void DueDates_Monthly(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due), Due(SalesTaxFrequency.Monthly, DateTime.Parse(periodEnd)));
    }

    [Fact(DisplayName = "GST Act s151-45(1)(a) and Lodge a Return 2026 Instrument s8(1): an annual return is due with the income tax return, 31 October, or the Monday after when that is a weekend")]
    public void DueDates_Yearly()
    {
        Assert.Equal(new DateTime(2027, 11, 1), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2024, 10, 31), Due(SalesTaxFrequency.Yearly, new DateTime(2024, 6, 30)));
    }

    [Fact(DisplayName = "GST Act s29-40 and ITAA 1997 s328-110: one regular method, cash basis allowed for small businesses")]
    public void FilingMethods()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", regular.Id);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact(DisplayName = "GST Act s23-15 and GST Regulations 2019 s23-15.01: register at A$75,000 GST turnover over 12 months")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("au-ato", threshold.AgencyId);
        Assert.Null(threshold.Region);
        Assert.Equal(75000m, threshold.Amount);
        Assert.Equal("AUD", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Contains("A$75,000", threshold.Text);
        Assert.Contains("A$150,000", threshold.Text);
    }

    [Fact(DisplayName = "Australian Consumer Law s48(7)(b): the single price shown to consumers includes the GST")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("AUD", Rules.Currency);
    }

    [Fact]
    public void FileDates()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
