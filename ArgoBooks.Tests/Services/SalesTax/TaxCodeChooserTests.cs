using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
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
    [InlineData("Ontario", "ON", "CA:hst-on")]
    [InlineData("Alberta", "AB", "CA:gst")]
    [InlineData("British Columbia", "BC", "CA:gst")]
    public void Sale_OntarioCompany_CustomerInProvince(string province, string region, string expected)
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "Canada", province);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("CA", choice.Place.Country);
        Assert.Equal(region, choice.Place.Region);
        Assert.Equal("ca-cra", choice.OwedToAgencyId);
    }

    private static TaxChoice SaleWithEveryFile(CompanyData data, string customer, bool isService)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Every();
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(Date, customer, null, isService));
    }

    [Fact]
    public void Sale_OntarioCompany_CustomerInTexas_IsAnExportCountedForTexas()
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = SaleWithEveryFile(data, customer, isService: false);

        Assert.Equal("CA:export", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("US", choice.Place.Country);
        Assert.Equal("TX", choice.Place.Region);
    }

    [Fact]
    public void Sale_EveryFile_OntarioGoodsToTexas_RegisteredInTexas_TakesTexasCode()
    {
        CompanyData data = Company("Canada", "Ontario", Registration("CA", "ca-cra"), Registration("US", "us-tx"));
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = SaleWithEveryFile(data, customer, isService: false);

        Assert.Equal("US:tx", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("us-tx", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_EveryFile_UkServicesToAUsConsumer_TakeUkVat()
    {
        CompanyData data = Company("United Kingdom", null, Registration("GB", "gb-hmrc"));
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = SaleWithEveryFile(data, customer, isService: true);

        Assert.Equal("GB:standard", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("gb-hmrc", choice.OwedToAgencyId);
        Assert.Equal("US", choice.Place.Country);
    }

    [Fact]
    public void Sale_EveryFile_UkServicesToAUsBusiness_AreOutsideTheScope()
    {
        CompanyData data = Company("United Kingdom", null, Registration("GB", "gb-hmrc"));
        string customer = AddCustomer(data, "United States", "Texas", "12-3456789");

        TaxChoice choice = SaleWithEveryFile(data, customer, isService: true);

        Assert.Equal("GB:outside-scope-services", choice.CodeId);
        Assert.True(choice.Unregistered);
    }

    [Theory]
    [InlineData(false, "DE:export")]
    [InlineData(true, "DE:standard")]
    public void Sale_EveryFile_GermanSaleToAUsConsumer_KeepsTheGermanTreatment(bool isService, string expected)
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string customer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = SaleWithEveryFile(data, customer, isService);

        Assert.Equal(expected, choice.CodeId);
        Assert.True(choice.Unregistered);
    }

    [Fact]
    public void Sale_PlaceGiven_TakesThePlaceOverTheCustomersAddress()
    {
        CompanyData data = Ontario();
        string customer = AddCustomer(data, "Canada", "Ontario");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, false, Place: new SupplyPlace { Country = "US", Region = "TX" }));

        Assert.Equal("CA:export", choice.CodeId);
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
        Assert.True(Chooser(Zedland()).PricesIncludeTaxByDefault());
        Assert.False(Chooser(Company("Egypt", null, Registration("EG", "custom:EG"))).PricesIncludeTaxByDefault());
    }

    [Fact]
    public void Sale_UncheckedHome_OwedWhereUnregistered_GetsTheCustomNoTaxCode()
    {
        CompanyData data = Company("Egypt", null, Registration("EG", "custom:EG"));
        string consumer = AddCustomer(data, "ZY", "");
        data.TaxCodes.Add(new TaxCode { Id = "custom:exempt", Name = "Exempt", Treatment = TaxTreatment.OutOfScope, Country = "EG" });

        TaxChoice without = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));
        data.TaxCodes.Add(new TaxCode { Id = "custom:none", Name = "No tax", Treatment = TaxTreatment.OutOfScope, Country = "EG" });
        TaxChoice with = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Null(without.CodeId);
        Assert.True(without.Unregistered);
        Assert.Equal("ZY", without.Place.Country);
        Assert.Equal("custom:none", with.CodeId);
        Assert.True(with.Unregistered);
    }

    [Fact]
    public void Sale_QuebecCompany_CustomerInQuebec_OwesRevenuQuebec()
    {
        CompanyData data = Company("Canada", "Quebec", Registration("CA", "ca-rq"));
        string customer = AddCustomer(data, "Canada", "Québec");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal("CA:gst-qst", choice.CodeId);
        Assert.Equal("QC", choice.Place.Region);
        Assert.Equal("ca-rq", choice.OwedToAgencyId);
    }

    [Theory]
    [InlineData("business", true, "ZZ:standard", "ZZ", false)]
    [InlineData("customer", false, "ZZ:none", "ZY", true)]
    public void Sale_Zedland_ExceptionPlaceWinsForCustomerAbroad(string place, bool toBusiness, string expected, string country, bool unregistered)
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.PlaceOfSupply.Exceptions.Add(new PlaceException { ProductKind = "accommodation", Place = place });
        CompanyData data = Zedland();
        string customer = AddCustomer(data, "ZY", "", toBusiness ? "ZY123456" : null);
        data.Products.Add(new Product { Id = "prd-1", Name = "Hotel room", ItemType = "Service", TaxKind = "accommodation" });

        TaxChoice choice = Chooser(data, zz, "ZY", "ZB").ForSale(new SaleContext(Date, customer, "prd-1", true));

        Assert.Equal(expected, choice.CodeId);
        Assert.Equal(country, choice.Place.Country);
        Assert.Equal(unregistered, choice.Unregistered);
    }

    [Fact]
    public void Sale_Zedland_PrecedingYearOverTheBlocThreshold_OwedAtDestination()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2026, 6, 1), 10500m, 2100m);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:none", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("ZY", choice.Place.Country);
    }

    [Fact]
    public void Sale_Zedland_ServicesTheDestinationDoesNotTaxDoNotCountTowardTheThreshold()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        data.Products.Add(new Product { Id = "prd-1", Name = "Consulting", ItemType = "Service" });
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);
        data.Revenues[^1].LineItems.Add(new LineItem { ProductId = "prd-1", Quantity = 1, UnitPrice = 10500m });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
    }

    [Fact]
    public void Sale_Zedland_RefundBringsTheYearUnderTheBlocThreshold_OwedAtHome()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);
        data.Payments.Add(new Payment
        {
            Id = "pay-1",
            RevenueId = data.Revenues[^1].Id,
            CustomerId = consumer,
            Date = new DateTime(2027, 2, 10),
            IsRefund = true,
            OriginalCurrency = "EUR",
            Amount = -1260m,
            AmountUSD = -1400m,
            RefundTaxAmount = -210m
        });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
    }

    [Fact]
    public void Sale_Zedland_TheSaleThatCrossesTheBlocThreshold_OwedAtDestination()
    {
        CompanyData data = Zedland();
        data.Settings.Localization.Currency = "EUR";
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 9000m, 1800m);

        TaxChoice under = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false, 1000m));
        TaxChoice crossing = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false, 1500m));

        Assert.Equal("ZZ:standard", under.CodeId);
        Assert.Equal("ZZ:none", crossing.CodeId);
        Assert.True(crossing.Unregistered);
        Assert.Equal("ZY", crossing.Place.Country);
    }

    [Fact]
    public void Sale_Zedland_OssRegistration_OwesDestinationUnderTheThreshold()
    {
        TaxRegistration oss = Registration("ZZ", "zz-oss", isOss: true);
        CompanyData data = Zedland(oss);
        string consumer = AddCustomer(data, "ZY", "");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZY:standard", choice.CodeId);
        Assert.Equal("zz-oss", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_Zedland_BlocFileMissing_OwedAtHome()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);

        TaxChoice choice = Chooser(data, SalesTaxTestRules.Fixture("ZZ"), "ZY").ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
    }

    [Fact]
    public void Sale_Zedland_OverTheThresholdWithDirectYlandRegistration_OwesYlandsAgency()
    {
        CompanyData data = Zedland(Registration("ZY", "zy-tax"), Registration("ZZ", "zz-oss", isOss: true));
        string consumer = AddCustomer(data, "ZY", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2100m);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(Date, consumer, null, false));

        Assert.Equal("ZY:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("zy-tax", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_UsCompany_UsesTheCodeLastUsedForTheCustomerThere()
    {
        CompanyData data = Texas();
        string regular = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 1, 5), Dallas);
        AddUsSale(data, regular, new DateTime(2027, 2, 5), Austin, "Texas");

        Assert.Equal(Austin, Chooser(data).ForSale(new SaleContext(Date, regular, null, false)).CodeId);
    }

    [Theory]
    [InlineData("noTax")]
    [InlineData("productKind")]
    [InlineData("uncovered")]
    [InlineData("draft")]
    [InlineData("cancelled")]
    [InlineData("future")]
    public void Sale_UsCompany_LastUsedSkipsCodesThatDoNotFitANewSale(string skipped)
    {
        CompanyData data = Texas();
        data.TaxCodes.Add(new TaxCode { Id = "custom:none", Name = "No tax", Treatment = TaxTreatment.OutOfScope, Country = "US" });
        data.TaxCodes.Add(new TaxCode
        {
            Id = "custom:tx-other", Name = "TX other", Treatment = TaxTreatment.Standard, Country = "US", Region = "TX",
            Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = "us-tx", Name = "Sales tax", Percent = 6.25m }]
        });
        string regular = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 1, 5), Dallas);
        var later = new DateTime(2027, 2, 5);
        switch (skipped)
        {
            case "noTax": AddUsSale(data, regular, later, "custom:none"); break;
            case "productKind": AddUsSale(data, regular, later, "CA:groceries"); break;
            case "uncovered": AddUsSale(data, regular, later, "custom:tx-other"); break;
            case "draft": AddUsInvoice(data, regular, later, Austin, InvoiceStatus.Draft); break;
            case "cancelled": AddUsInvoice(data, regular, later, Austin, InvoiceStatus.Cancelled); break;
            case "future": AddUsSale(data, regular, new DateTime(2027, 4, 1), Austin); break;
        }

        Assert.Equal(Dallas, Chooser(data).ForSale(new SaleContext(Date, regular, null, false)).CodeId);
    }

    [Fact]
    public void Sale_UsCompany_NewCustomer_GetsTheOwnersDefaultCodeForTheState()
    {
        CompanyData data = Texas();
        data.TaxCodes.Add(UsCode(Houston, "TX", 8.25m, isDefault: true));
        string regular = AddCustomer(data, "United States", "Texas");
        string newer = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 2, 5), Austin);

        Assert.Equal(Houston, Chooser(data).ForSale(new SaleContext(Date, newer, null, false)).CodeId);
    }

    [Fact]
    public void Sale_UsCompany_NewCustomer_WithNoDefault_GetsTheCodeLastUsedInTheState()
    {
        CompanyData data = Texas();
        string regular = AddCustomer(data, "United States", "Texas");
        string newer = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 2, 5), Austin);

        Assert.Equal(Austin, Chooser(data).ForSale(new SaleContext(Date, newer, null, false)).CodeId);
    }

    [Fact]
    public void Sale_UsCompany_NothingUsedYet_GetsTheFirstCodeMadeForTheState()
    {
        CompanyData data = Texas();
        string newer = AddCustomer(data, "United States", "Texas");

        Assert.Equal(Dallas, Chooser(data).ForSale(new SaleContext(Date, newer, null, false)).CodeId);
    }

    [Fact]
    public void Sale_UsCompany_PlaceOutsideTheUs_IgnoresTheCodeLastUsedThere()
    {
        CompanyData data = Texas();
        data.Settings.Company.SalesTaxRegistrations.Add(Registration("ZY", "zy-tax"));
        string consumer = AddCustomer(data, "ZY", "");
        data.Revenues.Add(new Revenue { Id = "rev-zy", Date = new DateTime(2027, 2, 5), CustomerId = consumer, TaxCodeId = "ZY:zero", SupplyPlace = new SupplyPlace { Country = "ZY" } });

        Assert.Equal("ZY:standard", Chooser(data).ForSale(new SaleContext(Date, consumer, null, false)).CodeId);
    }

    private static CompanyData NorthZedland() =>
        Company("Zedland", "North", Registration("ZZ", "zz-tax"), Registration("ZZ", "zz-federal"));

    [Theory]
    [InlineData("North", "ZZ:intra")]
    [InlineData("south", "ZZ:inter")]
    [InlineData("", "ZZ:intra")]
    public void Sale_WithinHomeRegion_PicksByTheCustomersRegion(string region, string expected)
    {
        CompanyData data = NorthZedland();
        string customer = AddCustomer(data, "Zedland", region);

        TaxChoice choice = Chooser(data, SalesTaxTestRules.ZedlandWithHomeRegionCodes()).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    [Theory]
    [InlineData("North", "ZZ:intra")]
    [InlineData("South", "ZZ:inter")]
    public void Purchase_WithinHomeRegion_PicksByTheSuppliersRegion(string region, string expected)
    {
        CompanyData data = NorthZedland();
        string supplier = AddSupplier(data, "Zedland", region);

        TaxChoice choice = Chooser(data, SalesTaxTestRules.ZedlandWithHomeRegionCodes()).ForPurchase(new PurchaseContext(Date, supplier, null, null, false));

        Assert.Equal(expected, choice.CodeId);
    }

    [Fact]
    public void Purchase_WithinHomeRegion_CompanyInAnotherCountry_IsAnotherRegion()
    {
        CompanyData data = Company("Yland", "North", Registration("ZZ", "zz-tax"), Registration("ZZ", "zz-federal"));
        string supplier = AddSupplier(data, "Zedland", "North");

        TaxChoice choice = Chooser(data, SalesTaxTestRules.ZedlandWithHomeRegionCodes(), "ZY", "ZB").ForPurchase(new PurchaseContext(Date, supplier, null, null, false));

        Assert.Equal("ZZ:inter", choice.CodeId);
    }

    [Theory]
    [InlineData("", "ZZ:intra")]
    [InlineData("South", "ZZ:inter")]
    public void Sale_WithinHomeRegion_CompanyWithNoRegion_BlankMatchesBlank(string region, string expected)
    {
        CompanyData data = Company("Zedland", null, Registration("ZZ", "zz-tax"), Registration("ZZ", "zz-federal"));
        string customer = AddCustomer(data, "Zedland", region);

        TaxChoice choice = Chooser(data, SalesTaxTestRules.ZedlandWithHomeRegionCodes()).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
    }

    private static SalesTaxRules ZedlandWithAnIsle()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.PlaceOfSupply.Territories = [["Isle", "The Isle"]];
        return zz;
    }

    [Theory]
    [InlineData("Mainland", "Isle", false, "ZZ:zero")]
    [InlineData("Isle", "Mainland", false, "ZZ:zero")]
    [InlineData("Mainland", "Mainland", false, "ZZ:standard")]
    [InlineData("Isle", "the isle", false, "ZZ:standard")]
    [InlineData("Mainland", "Isle", true, "ZZ:standard")]
    public void Sale_GoodsToAnotherTerritory_IsAnExport(string home, string region, bool isService, string expected)
    {
        CompanyData data = Company("Zedland", home, Registration("ZZ", "zz-tax"));
        string customer = AddCustomer(data, "Zedland", region);

        TaxChoice choice = Chooser(data, ZedlandWithAnIsle()).ForSale(new SaleContext(Date, customer, null, isService));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
        if (expected == "ZZ:zero")
        {
            Assert.Equal(home, choice.Place.Region);
        }
    }

    [Fact]
    public void Purchase_GoodsFromAnotherTerritory_HasNoTax()
    {
        CompanyData data = Company("Zedland", "Mainland", Registration("ZZ", "zz-tax"));
        string supplier = AddSupplier(data, "Zedland", "Isle");
        TaxCodeChooser chooser = Chooser(data, ZedlandWithAnIsle());

        TaxChoice goods = chooser.ForPurchase(new PurchaseContext(Date, supplier, null, null, false));
        TaxChoice service = chooser.ForPurchase(new PurchaseContext(Date, supplier, null, null, true));

        Assert.Equal("ZZ:none", goods.CodeId);
        Assert.False(goods.Unregistered);
        Assert.Equal("Isle", goods.Place.Region);
        Assert.Equal("ZZ:standard", service.CodeId);
    }

    [Fact]
    public void Sale_BusinessServicesOutsideTheBloc_UseTheirOwnCode()
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Codes.Add(new TaxCodeRule
        {
            Id = "outside-services", Name = "Outside the scope", Treatment = TaxTreatment.OutOfScope, ForPurchases = false, InvoiceNote = "Outside the scope"
        });
        zz.PlaceOfSupply.BusinessServicesOutsideBlocCode = "outside-services";
        CompanyData data = Zedland();
        string ylander = AddCustomer(data, "ZY", "", "ZY123456");
        string egyptian = AddCustomer(data, "Egypt", "", "EG123456");

        TaxCodeChooser chooser = Chooser(data, zz, "ZY", "ZB");
        TaxCodeChooser unset = Chooser(data, SalesTaxTestRules.Fixture("ZZ"), "ZY", "ZB");

        Assert.Equal("ZZ:reverse-charge-sale", chooser.ForSale(new SaleContext(Date, ylander, null, true)).CodeId);
        Assert.Equal("ZZ:outside-services", chooser.ForSale(new SaleContext(Date, egyptian, null, true)).CodeId);
        Assert.Equal("ZZ:reverse-charge-sale", unset.ForSale(new SaleContext(Date, egyptian, null, true)).CodeId);
    }

    [Theory]
    [InlineData("small", "ZZ:small")]
    [InlineData("regular", "ZZ:standard")]
    public void Sale_MethodWithItsOwnSalesCode_StartsThere(string method, string expected)
    {
        SalesTaxRules zz = SalesTaxTestRules.Fixture("ZZ");
        zz.Parts.Add(SalesTaxTestRules.Part("zz-small", "zz-tax", 0m));
        zz.Codes.Add(new TaxCodeRule { Id = "small", Name = "Small-scale", Treatment = TaxTreatment.Exempt, Parts = [new CodePartRule { PartId = "zz-small" }] });
        zz.FilingMethods.Add(new FilingMethodRule
        {
            Id = "small", Name = "Small-scale", Kind = FilingMethodKind.PercentOfSales, Base = FilingMethodRule.TaxExcluded, DefaultSalesCode = "small",
            Rates = [new SchemeRateRule { Option = "general", Name = "General", From = new DateTime(2020, 1, 1), Percent = 1m }]
        });
        zz.Agency("zz-tax")!.FilingMethods.Add("small");
        TaxRegistration registration = Registration("ZZ", "zz-tax");
        registration.FilingMethodId = method;
        CompanyData data = Company("Zedland", null, registration);
        string customer = AddCustomer(data, "Zedland", "");

        TaxChoice choice = Chooser(data, zz).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("zz-tax", choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_OwnerCodeStandsInWhereTheFileHasNoDefault()
    {
        CompanyData data = Company("United States", "Alaska", Registration("US", "us-ak-arsstc"));
        data.TaxCodes.Add(UsCode("custom:juneau", "AK", 5m, agencyId: "us-ak-arsstc"));
        string customer = AddCustomer(data, "United States", "Alaska");

        TaxChoice registered = Chooser(data, SalesTaxTestRules.Load("US")).ForSale(new SaleContext(Date, customer, null, false));
        data.Settings.Company.SalesTaxRegistrations.Clear();
        TaxChoice unregistered = Chooser(data, SalesTaxTestRules.Load("US")).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal("custom:juneau", registered.CodeId);
        Assert.False(registered.Unregistered);
        Assert.Equal("us-ak-arsstc", registered.OwedToAgencyId);
        Assert.Equal("US:none", unregistered.CodeId);
        Assert.True(unregistered.Unregistered);
    }

    [Fact]
    public void Sale_OwnerCodeForAnotherRegion_NeverStandsIn()
    {
        const string texasCode = "custom:us-tx-8.25";
        CompanyData data = Company("United States", "Texas", Registration("US", "us-tx"));
        data.TaxCodes.Add(UsCode(texasCode, "TX", 8.25m, agencyId: "us-tx"));
        string customer = AddCustomer(data, "United States", "California");
        AddUsSale(data, customer, new DateTime(2027, 2, 5), texasCode, "CA");

        TaxChoice choice = Chooser(data, SalesTaxTestRules.Load("US")).ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal("US:none", choice.CodeId);
        Assert.True(choice.Unregistered);
    }

    private const string Dallas = "custom:tx-dallas";
    private const string Austin = "custom:tx-austin";
    private const string Houston = "custom:tx-houston";

    private static CompanyData Texas()
    {
        CompanyData data = Company("United States", "Texas", Registration("US", "custom:US"));
        data.TaxCodes.Add(UsCode(Dallas, "TX", 8.25m));
        data.TaxCodes.Add(UsCode(Austin, "TX", 8.25m));
        return data;
    }

    private static void AddUsSale(CompanyData data, string customerId, DateTime date, string codeId, string region = "TX") =>
        data.Revenues.Add(new Revenue
        {
            Id = "rev-" + (data.Revenues.Count + 1),
            Date = date,
            CustomerId = customerId,
            TaxCodeId = codeId,
            SupplyPlace = new SupplyPlace { Country = "US", Region = region }
        });

    private static void AddUsInvoice(CompanyData data, string customerId, DateTime date, string codeId, InvoiceStatus status) =>
        data.Invoices.Add(new Invoice
        {
            Id = "inv-" + (data.Invoices.Count + 1),
            CustomerId = customerId,
            IssueDate = date,
            Status = status,
            SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" },
            LineItems = [new LineItem { Quantity = 1, UnitPrice = 100m, TaxCodeId = codeId }]
        });

    private static TaxCodeChooser Chooser(CompanyData data, SalesTaxRules home, params string[] fixtures)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        IEnumerable<SalesTaxRules> files = new[] { SalesTaxTestRules.Load("CA"), home }.Concat(fixtures.Select(SalesTaxTestRules.Fixture));
        var rules = new SalesTaxRulesService(new UsCachePlatformService(cache), files, builtIn: false);
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static TaxCode UsCode(string id, string state, decimal percent, bool isDefault = false, string agencyId = "custom:US") => new()
    {
        Id = id,
        Name = $"{state} {percent}%",
        Treatment = TaxTreatment.Standard,
        Country = "US",
        Region = state,
        IsDefault = isDefault,
        Parts = [new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = agencyId, Name = "Sales tax", Percent = percent }]
    };

    [Fact]
    public void Sale_UsCompany_OneChooserAcrossAnImport_SeesSalesAddedRemovedAndMovedSinceItsLastChoice()
    {
        CompanyData data = Texas();
        string regular = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 1, 5), Dallas);
        TaxCodeChooser chooser = Chooser(data);
        var sale = new SaleContext(Date, regular, null, false);
        Assert.Equal(Dallas, chooser.ForSale(sale).CodeId);

        AddUsSale(data, regular, new DateTime(2027, 2, 5), Austin);
        Assert.Equal(Austin, chooser.ForSale(sale).CodeId);

        data.Revenues.RemoveAt(1);
        Assert.Equal(Dallas, chooser.ForSale(sale).CodeId);

        AddUsSale(data, regular, new DateTime(2027, 2, 5), Austin, "CA");
        Assert.Equal(Dallas, chooser.ForSale(sale).CodeId);
        Revenue moved = data.Revenues[^1];
        moved.SupplyPlace = new SupplyPlace { Country = "US", Region = "TX" };
        chooser.Remember(moved);
        Assert.Equal(Austin, chooser.ForSale(sale).CodeId);
    }

    [Fact]
    public void Sale_UsCompany_AnInvoiceChangedInPlaceDuringAnImport_IsFoundWhereAFullScanFindsIt()
    {
        CompanyData data = Texas();
        string regular = AddCustomer(data, "United States", "Texas");
        string other = AddCustomer(data, "United States", "Texas");
        AddUsSale(data, regular, new DateTime(2027, 1, 10), Dallas);
        AddUsInvoice(data, other, new DateTime(2027, 1, 1), Austin, InvoiceStatus.Sent);
        TaxCodeChooser chooser = Chooser(data);
        var sale = new SaleContext(Date, regular, null, false);
        Assert.Equal(Dallas, chooser.ForSale(sale).CodeId);

        Invoice invoice = data.Invoices[0];
        invoice.CustomerId = regular;
        invoice.IssueDate = new DateTime(2027, 2, 5);
        chooser.Remember(invoice);

        Assert.Equal(Chooser(data).ForSale(sale).CodeId, chooser.ForSale(sale).CodeId);
        Assert.Equal(Austin, chooser.ForSale(sale).CodeId);
    }

    private static TaxChoice SaleWith(SalesTaxRulesService rules, CompanyData data, string? customer, bool isService, string? productId = null) =>
        new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(Date, customer, productId, isService));

    private static CompanyData BritishColumbia() =>
        Company("Canada", "British Columbia", Registration("CA", "ca-cra"), Registration("CA", "ca-bc"));

    [Fact]
    public void Sale_BcCompany_ServiceToABcCustomer_TakesGstOnly_AndGoodsTakeGstAndPst()
    {
        CompanyData data = BritishColumbia();
        string customer = AddCustomer(data, "Canada", "British Columbia");
        TaxCodeChooser chooser = Chooser(data);

        TaxChoice service = chooser.ForSale(new SaleContext(Date, customer, null, true));
        TaxChoice goods = chooser.ForSale(new SaleContext(Date, customer, null, false));

        Assert.Equal("CA:gst-bc-services", service.CodeId);
        Assert.Equal("ca-cra", service.OwedToAgencyId);
        Assert.Equal("CA:gst-pst-bc", goods.CodeId);
    }

    [Fact]
    public void Sale_BcCompany_SoftwareSoldAsAService_KeepsPst()
    {
        CompanyData data = BritishColumbia();
        string customer = AddCustomer(data, "Canada", "British Columbia");
        data.Products.Add(new Product { Id = "prd-app", Name = "App licence", ItemType = "Service", TaxKind = "digitalServices" });

        Assert.Equal("CA:gst-pst-bc-digital", Chooser(data).ForSale(new SaleContext(Date, customer, "prd-app", true)).CodeId);
    }

    [Fact]
    public void Purchase_BcCompany_ServiceFromABcSupplier_ClaimsNoPst()
    {
        CompanyData data = BritishColumbia();
        string supplier = AddSupplier(data, "Canada", "British Columbia");
        TaxCodeChooser chooser = Chooser(data);

        Assert.Equal("CA:gst-bc-services", chooser.ForPurchase(new PurchaseContext(Date, supplier, null, null, true)).CodeId);
        Assert.Equal("CA:gst-pst-bc", chooser.ForPurchase(new PurchaseContext(Date, supplier, null, null, false)).CodeId);
    }

    private static readonly SalesTaxRulesService Europe = SalesTaxTestRules.Service("EU", "FR", "DE", "DK", "SE", "GB");

    [Fact]
    public void Sale_FrenchGoodsToABelgianConsumer_TakeFrenchVatUnderTheThreshold_AndCountTowardIt()
    {
        CompanyData data = Company("France", null, Registration("FR", "fr-dgfip"));
        string consumer = AddCustomer(data, "Belgium", "");

        TaxChoice under = SaleWith(Europe, data, consumer, false);
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 2205m);
        TaxChoice over = SaleWith(Europe, data, consumer, false);

        Assert.Equal("FR:standard", under.CodeId);
        Assert.False(under.Unregistered);
        Assert.Equal("FR", under.Place.Country);
        Assert.Equal("FR:none", over.CodeId);
        Assert.True(over.Unregistered);
        Assert.Equal("BE", over.Place.Country);
        UnregisteredPlace belgium = Assert.Single(UnregisteredSales.ByPlace(data, 2027, Europe, new DateTime(2027, 3, 31)), p => p.Country == "BE");
        Assert.Equal(10500m, belgium.Total);
        Assert.Equal(10000m, belgium.Threshold);
    }

    [Theory]
    [InlineData("France", "FR12345678901")]
    [InlineData("Belgium", "BE0123456789")]
    public void Sale_GermanGoodsToABusinessInAnotherMember_AreATaxFreeIntraEuSupply(string country, string taxNumber)
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string business = AddCustomer(data, country, "", taxNumber);

        TaxChoice choice = SaleWith(Europe, data, business, false);

        Assert.Equal("DE:eu-supply", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("de-fa", choice.OwedToAgencyId);
    }

    [Theory(DisplayName = "VAT Directive art. 138(1)(b): a tax number that cannot be the member's VAT number leaves the sale taxed as one to a consumer")]
    [InlineData("n/a")]
    [InlineData("DE123456789")]
    public void Sale_GermanGoodsToAFrenchCustomerWithoutAVatNumber_TakeGermanVat(string taxNumber)
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string customer = AddCustomer(data, "France", "", taxNumber);

        Assert.Equal("DE:standard", SaleWith(Europe, data, customer, false).CodeId);
    }

    private static string AddDigitalProduct(CompanyData data)
    {
        data.Products.Add(new Product { Id = "prd-ebook", Name = "E-book", ItemType = "Service", TaxKind = "digitalServices" });
        return "prd-ebook";
    }

    [Fact]
    public void Sale_DanishDigitalServiceToASwedishConsumer_UnderTheThreshold_TakesDanishVat()
    {
        CompanyData data = Company("Denmark", null, Registration("DK", "dk-skat"));
        string consumer = AddCustomer(data, "Sweden", "");

        TaxChoice choice = SaleWith(Europe, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("DK:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("DK", choice.Place.Country);
    }

    [Fact]
    public void Sale_DanishDigitalServiceToASwedishConsumer_OverTheThreshold_WithOss_TakesSwedishVat()
    {
        TaxRegistration oss = Registration("DK", "dk-oss", isOss: true);
        CompanyData data = Company("Denmark", null, Registration("DK", "dk-skat"), oss);
        string consumer = AddCustomer(data, "Sweden", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 10500m, 0m);

        TaxChoice choice = SaleWith(Europe, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("SE:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("SE", choice.Place.Country);
        Assert.Equal(oss.AgencyId, choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_DanishDigitalServiceToASwedishBusiness_IsReverseCharged()
    {
        CompanyData data = Company("Denmark", null, Registration("DK", "dk-skat"));
        string business = AddCustomer(data, "Sweden", "", "SE556677889901");

        Assert.Equal("DK:reverse-charge-sale", SaleWith(Europe, data, business, true, AddDigitalProduct(data)).CodeId);
    }

    [Fact]
    public void Sale_BritishDigitalServiceToAFrenchConsumer_IsOutsideUkVat_AndOwedInFrance()
    {
        CompanyData data = Company("United Kingdom", null, Registration("GB", "gb-hmrc"));
        string consumer = AddCustomer(data, "France", "");

        TaxChoice choice = SaleWith(Europe, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("GB:none", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("FR", choice.Place.Country);
    }

    [Fact]
    public void Sale_GermanDigitalServiceToAUsConsumer_IsOutsideGermanVat()
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string consumer = AddCustomer(data, "United States", "Texas");

        TaxChoice choice = SaleWith(Europe, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("DE:none", choice.CodeId);
        Assert.Equal("US", choice.Place.Country);
    }
    private static readonly SalesTaxRulesService EuropeEast = SalesTaxTestRules.Service("EU", "DE", "GR", "EE");

    [Fact]
    public void Sale_GermanGoodsToAGreekConsumer_UnderTheThreshold_TakeGermanVat_AndCountTowardIt()
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string consumer = AddCustomer(data, "Greece", "");

        TaxChoice choice = SaleWith(EuropeEast, data, consumer, false);
        AddSale(data, consumer, new DateTime(2027, 2, 1), 3000m, 570m);

        Assert.Equal("DE:standard", choice.CodeId);
        Assert.False(choice.Unregistered);
        UnregisteredPlace greece = Assert.Single(UnregisteredSales.ByPlace(data, 2027, EuropeEast, new DateTime(2027, 3, 31)), p => p.Country == "GR");
        Assert.Equal(3000m, greece.Total);
    }

    [Fact]
    public void Sale_GermanDigitalServiceToAGreekConsumer_UnderTheThreshold_TakesGermanVat()
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string consumer = AddCustomer(data, "Greece", "");

        TaxChoice choice = SaleWith(EuropeEast, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("DE:standard", choice.CodeId);
        Assert.Equal("DE", choice.Place.Country);
    }

    private static string AddConsulting(CompanyData data)
    {
        data.Products.Add(new Product { Id = "prd-consulting", Name = "Consulting", ItemType = "Service" });
        return "prd-consulting";
    }

    private static TaxRegistration GermanOss() => Registration("DE", "de-oss", isOss: true);

    [Fact]
    public void Sale_GermanConsultingToAnEstonianConsumer_OverTheThresholdOnOss_TakesGermanVat()
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"), GermanOss());
        string consumer = AddCustomer(data, "Estonia", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 12000m, 0m);

        TaxChoice choice = SaleWith(EuropeEast, data, consumer, true, AddConsulting(data));

        Assert.Equal("DE:standard", choice.CodeId);
        Assert.Equal("DE", choice.Place.Country);
    }

    [Fact]
    public void Sale_GermanDigitalServiceToAnEstonianConsumer_OverTheThresholdOnOss_TakesEstonianVat()
    {
        TaxRegistration oss = GermanOss();
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"), oss);
        string consumer = AddCustomer(data, "Estonia", "");
        AddSale(data, consumer, new DateTime(2027, 2, 1), 12000m, 0m);

        TaxChoice choice = SaleWith(EuropeEast, data, consumer, true, AddDigitalProduct(data));

        Assert.Equal("EE:standard", choice.CodeId);
        Assert.Equal(oss.AgencyId, choice.OwedToAgencyId);
    }

    [Fact]
    public void Sale_GermanConsultingToEstonianConsumers_DoesNotCountTowardTheThreshold()
    {
        CompanyData data = Company("Germany", null, Registration("DE", "de-fa"));
        string consumer = AddCustomer(data, "Estonia", "");
        string consulting = AddConsulting(data);
        data.Revenues.Add(new Revenue
        {
            Id = "rev-consulting", Date = new DateTime(2027, 2, 1), CustomerId = consumer, OriginalCurrency = "EUR", Total = 20000m,
            LineItems = [new LineItem { ProductId = consulting, Quantity = 1, UnitPrice = 20000m }]
        });

        TaxChoice goods = SaleWith(EuropeEast, data, consumer, false);

        Assert.Equal("DE:standard", goods.CodeId);
        Assert.DoesNotContain(UnregisteredSales.ByPlace(data, 2027, EuropeEast, new DateTime(2027, 3, 31)), p => p.Country == "EE" && p.Total != 0);
    }
}
