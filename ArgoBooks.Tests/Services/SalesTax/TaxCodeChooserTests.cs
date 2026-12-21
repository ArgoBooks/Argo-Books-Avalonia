using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class TaxCodeChooserTests
{
    private static readonly DateTime Date = new(2027, 3, 15);

    private static CompanyData Company(string country, string? province, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static TaxRegistration Registration(string country, string agencyId, bool isOss = false) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, IsHome = !isOss, IsOss = isOss };

    private static CompanyData Ontario() => Company("Canada", "Ontario", Registration("CA", "ca-cra"));

    private static CompanyData Zedland(params TaxRegistration[] more) =>
        Company("Zedland", null, [Registration("ZZ", "zz-tax"), .. more]);

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1),
            Address = new Address { Country = country, State = state },
            TaxNumber = taxNumber
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static string AddSupplier(CompanyData data, string country, string state)
    {
        var supplier = new Supplier { Id = "sup-" + (data.Suppliers.Count + 1), Address = new Address { Country = country, State = state } };
        data.Suppliers.Add(supplier);
        return supplier.Id;
    }

    private static void AddSale(CompanyData data, string customerId, DateTime date, decimal beforeTax, decimal tax) =>
        data.Revenues.Add(new Revenue
        {
            Id = "rev-" + (data.Revenues.Count + 1),
            Date = date,
            CustomerId = customerId,
            OriginalCurrency = "EUR",
            Total = beforeTax + tax,
            TaxAmount = tax
        });

    [Theory]
    [InlineData("Ontario", "CA:hst-on")]
    [InlineData("Alberta", "CA:gst")]
    [InlineData("British Columbia", "CA:gst")]
    public void Sale_OntarioCompany_CustomerInProvince(string province, string expected)
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "Canada", province);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("CA", choice.Place.Country);
        Assert.Equal(RegionCodes.Normalize("CA", province), choice.Place.Region);
        Assert.Equal("ca-cra", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_OntarioCompany_CustomerInTexas_IsAnExport()
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal("CA:export", choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    [Fact]
    public void Sale_OntarioCompany_GroceriesProduct_GetsGroceriesCode()
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "Canada", "Ontario");
        data.Products.Add(new Product { Id = "prd-1", Name = "Bread", TaxKind = "groceries" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, "prd-1", false));

        Assert.Equal("CA:groceries", choice.CodeId);
    }

    [Fact]
    public void Sale_OntarioCompany_CustomerWithNoAddress_IsTaxedAtTheBusinessPlace()
    {
        CompanyData data = Ontario();
        data.Customers.Add(new Customer { Id = "cus-1" });

        TaxCodeChooser chooser = Chooser(data);

        Assert.Equal("CA:hst-on", chooser.ForSale(new SaleContext(Date, "cus-1", null, false)).CodeId);
        Assert.Equal("CA:hst-on", chooser.ForSale(new SaleContext(Date, "cus-missing", null, false)).CodeId);
        Assert.Equal("CA:hst-on", chooser.ForSale(new SaleContext(Date, null, null, true)).CodeId);
    }

    [Fact]
    public void Purchase_OntarioCompany_MealsFromOntarioSupplier()
    {
        CompanyData data = Ontario();
        string supplier = AddSupplier(data, "Canada", "Ontario");
        data.Categories.Add(new Category { Id = "cat-1", Name = "Meals", Type = CategoryType.Expense, PurchaseKind = "meals" });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(Date, supplier, null, "cat-1", false));

        Assert.Equal("CA:meals-hst-on", choice.CodeId);
    }

    [Fact]
    public void Purchase_CategoryWithItsOwnCode_GetsIt()
    {
        CompanyData data = Ontario();
        string supplier = AddSupplier(data, "Canada", "Ontario");
        data.Categories.Add(new Category { Id = "cat-1", Name = "Supplies", Type = CategoryType.Expense, PurchaseKind = "meals", TaxCodeId = "CA:zero" });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(Date, supplier, null, "cat-1", false));

        Assert.Equal("CA:zero", choice.CodeId);
    }

    [Fact]
    public void Sale_Zedland_ServiceToBusinessInYland_IsReverseCharged()
    {
        CompanyData data = Zedland();
        string customer = AddCustomer(data, "ZY", "", "ZY123456");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, true));

        Assert.Equal("ZZ:reverse-charge-sale", choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    [Fact]
    public void Sale_Zedland_GoodsToYlandConsumer_UnderTheBlocThreshold_OwedAtHome()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        string business = AddCustomer(data, "ZY", "", "ZY123456");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 9000m, 1800m);
        AddSale(data, business, new DateTime(2027, 2, 2), 5000m, 0m);
        AddSale(data, consumer, new DateTime(2026, 11, 1), 5000m, 1000m);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("ZZ", choice.Place.Country);
        Assert.Equal("zz-tax", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_Zedland_GoodsToYlandConsumer_OverTheBlocThreshold_WithoutOss_IsUnregistered()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:none", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("ZY", choice.Place.Country);
        Assert.Null(choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_Zedland_GoodsToYlandConsumer_OverTheBlocThreshold_WithOss_OwesYlandVatThroughOss()
    {
        TaxRegistration oss = Registration("ZZ", "zz-oss", isOss: true);
        CompanyData data = Zedland(oss);
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZY:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("ZY", choice.Place.Country);
        Assert.Equal(oss.AgencyId, choice.OwedToAgencyId);
    }

    [Fact]
    public void Purchase_Zedland_ServiceFromYlandSupplier_IsReverseCharged()
    {
        CompanyData data = Zedland();
        string supplier = AddSupplier(data, "ZY", "");

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(Date, supplier, null, null, true));

        Assert.Equal("ZZ:reverse-charge-purchase", choice.CodeId);
    }

    [Fact]
    public void PricesIncludeTaxByDefault_FollowsTheHomeFile()
    {
        Assert.False(Chooser(Ontario()).PricesIncludeTaxByDefault());
        Assert.Equal(SalesTaxTestRules.Fixture("ZZ").PricesIncludeTax, Chooser(Zedland()).PricesIncludeTaxByDefault());
        Assert.False(Chooser(Company("Egypt", null, Registration("EG", "custom:EG"))).PricesIncludeTaxByDefault());
    }

    [Fact]
    public void Sale_UncheckedHome_OwedWhereUnregistered_GetsTheCustomNoTaxCode()
    {
        CompanyData data = Company("Egypt", null, Registration("EG", "custom:EG"));
        string consumer = AddCustomer(data, "ZY", "");

        TaxChoice without = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));
        data.TaxCodes.Add(new TaxCode { Id = "custom:no-tax", Name = "No tax", Treatment = TaxTreatment.OutOfScope, Country = "EG" });
        TaxChoice with = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Null(without.CodeId);
        Assert.True(without.Unregistered);
        Assert.Equal("ZY", without.Place.Country);
        Assert.Equal("custom:no-tax", with.CodeId);
        Assert.True(with.Unregistered);
    }

    [Fact]
    public void Sale_UsCompany_UsesTheCodeLastUsedForTheCustomerThereThenTheStatesCode()
    {
        CompanyData data = Company("United States", "Texas", Registration("US", "custom:US"));
        data.TaxCodes.Add(UsCode("custom:tx-dallas", "TX", 8.25m));
        data.TaxCodes.Add(UsCode("custom:tx-austin", "TX", 8.25m));
        string regular = AddCustomer(data, "United States", "Texas");
        string newer = AddCustomer(data, "United States", "Texas");
        data.Revenues.Add(new Revenue { Id = "rev-1", Date = new DateTime(2027, 1, 5), CustomerId = regular, TaxCodeId = "custom:tx-dallas", SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" } });
        data.Revenues.Add(new Revenue { Id = "rev-2", Date = new DateTime(2027, 2, 5), CustomerId = regular, TaxCodeId = "custom:tx-austin", SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" } });

        TaxCodeChooser chooser = Chooser(data);

        Assert.Equal("custom:tx-austin", chooser.ForSale(new SaleContext(Date, regular, null, false)).CodeId);
        Assert.Equal("custom:tx-dallas", chooser.ForSale(new SaleContext(Date, newer, null, false)).CodeId);
    }

    private static TaxCode UsCode(string id, string state, decimal percent) => new()
    {
        Id = id,
        Name = $"{state} {percent}%",
        Treatment = TaxTreatment.Standard,
        Country = "US",
        Region = state,
        Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "custom:US", Name = "Sales tax", Percent = percent }]
    };
}
