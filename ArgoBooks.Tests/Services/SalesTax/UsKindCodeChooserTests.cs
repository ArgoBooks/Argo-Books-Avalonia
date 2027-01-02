using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class UsKindCodeChooserTests
{
    private static readonly DateTime Date = new(2027, 3, 15);

    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("US");

    private static CompanyData Company(string state, params string[] agencies)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = state;
        foreach (string agency in agencies)
            data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-" + agency, Country = "US", AgencyId = agency, IsHome = true });
        return data;
    }

    private static TaxCode OwnerCode(string id, string state, params (string Agency, string Name, decimal Percent)[] parts) => new()
    {
        Id = id,
        Name = $"{state} {parts.Sum(p => p.Percent)}%",
        Treatment = TaxTreatment.Standard,
        Country = "US",
        Region = state,
        IsDefault = true,
        Parts = parts.Select(p => new TaxCodePart { Id = TaxCodePart.NewId(), AgencyId = p.Agency, Name = p.Name, Percent = p.Percent, ClaimableShare = 0 }).ToList()
    };

    private static string AddProduct(CompanyData data, string kind, decimal price = 10m)
    {
        var product = new Product { Id = "prd-" + (data.Products.Count + 1), Name = kind, TaxKind = kind, UnitPrice = price };
        data.Products.Add(product);
        return product.Id;
    }

    private static TaxChoice Sale(CompanyData data, string? productId) =>
        new TaxCodeChooser(data, new TaxCodeCatalog(data, Rules), Rules).ForSale(new SaleContext(Date, null, productId, false));

    private static decimal TaxOn(CompanyData data, string? codeId, decimal amount) =>
        TaxPartMath.Tax(TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, Date)!, amount, false));

    // TN Sales and Use Tax Manual (August 2026) p.203: food is taxed at the 4% state rate plus the local rate.
    [Fact]
    public void Tennessee_Groceries_KeepTheOwnersLocalRate_OnTheFoodRate()
    {
        CompanyData data = Company("Tennessee", "us-tn");
        data.TaxCodes.Add(OwnerCode("custom:nashville", "TN", ("us-tn", "Tennessee sales tax", 7m), ("us-tn", "Davidson County", 2.25m)));

        TaxChoice choice = Sale(data, AddProduct(data, "groceries"));

        Assert.Equal("US:tn-groceries+custom:nashville", choice.CodeId);
        ResolvedTaxCode code = new TaxCodeCatalog(data, Rules).Resolve(choice.CodeId, Date)!;
        Assert.Equal(6.25m, code.Percent);
        Assert.Equal("Tennessee food 6.25%", code.Name);
        Assert.Equal(["us-tn-groceries", "Davidson County"], code.Parts.Select(p => p.PartId == "us-tn-groceries" ? p.PartId : p.Name));
        Assert.Equal(6.25m, TaxOn(data, choice.CodeId, 100m));
    }

    [Fact]
    public void Tennessee_OneCombinedPart_GivesALocalPartForWhatLiesAboveTheStateRate()
    {
        CompanyData data = Company("Tennessee", "us-tn");
        data.TaxCodes.Add(OwnerCode("custom:nashville", "TN", ("us-tn", "Sales tax", 9.25m)));

        ResolvedTaxCode code = new TaxCodeCatalog(data, Rules).Resolve(Sale(data, AddProduct(data, "groceries")).CodeId, Date)!;

        ResolvedPart local = code.Parts.Single(p => p.PartId != "us-tn-groceries");
        Assert.Equal(TaxCodeCatalog.LocalPartName, local.Name);
        Assert.Equal(2.25m, local.Percent);
        Assert.Equal("us-tn", local.AgencyId);
    }

    // ALDOR food notices: the state rate on food is 2%, and local taxes stay at their general rate; Alabama local tax is filed through ONE SPOT.
    [Fact]
    public void Alabama_Groceries_KeepTheLocalPartOwedToOneSpot()
    {
        CompanyData data = Company("Alabama", "us-al", "us-al-local");
        data.TaxCodes.Add(OwnerCode("custom:birmingham", "AL", ("us-al", "Alabama sales tax", 4m), ("us-al-local", "Birmingham and Jefferson County", 6m)));

        TaxChoice choice = Sale(data, AddProduct(data, "groceries"));

        Assert.Equal("US:al-groceries+custom:birmingham", choice.CodeId);
        Assert.Equal(8.00m, TaxOn(data, choice.CodeId, 100m));
        Assert.Contains(new TaxCodeCatalog(data, Rules).Resolve(choice.CodeId, Date)!.Parts, p => p.AgencyId == "us-al-local" && p.Percent == 6m);
    }

    // Arkansas Act 1008 of 2025: no state tax on groceries from 2026-01-01; city and county taxes still apply.
    [Fact]
    public void Arkansas_Groceries_OweOnlyTheLocalRate()
    {
        CompanyData data = Company("Arkansas", "us-ar");
        data.TaxCodes.Add(OwnerCode("custom:little-rock", "AR", ("us-ar", "Arkansas sales tax", 6.5m), ("us-ar", "Pulaski County and Little Rock", 3m)));

        TaxChoice choice = Sale(data, AddProduct(data, "groceries"));

        Assert.Equal(3.00m, TaxOn(data, choice.CodeId, 100m));
    }

    [Fact]
    public void Tennessee_GeneralSale_KeepsTheOwnersCode_AfterAGrocerySale()
    {
        CompanyData data = Company("Tennessee", "us-tn");
        data.TaxCodes.Add(OwnerCode("custom:nashville", "TN", ("us-tn", "Tennessee sales tax", 7m), ("us-tn", "Davidson County", 2.25m)));
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = "United States", State = "Tennessee" } });
        data.Revenues.Add(new Revenue
        {
            Id = "rev-1", Date = Date.AddDays(-1), CustomerId = "cus-1", TaxCodeId = "US:tn-groceries+custom:nashville",
            SupplyPlace = new SupplyPlace { Country = "US", Region = "TN" }
        });

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, Rules), Rules).ForSale(new SaleContext(Date, "cus-1", null, false));

        Assert.Equal("custom:nashville", choice.CodeId);
    }

    [Fact]
    public void OwnersCode_HeldByAGrocerySale_IsInUse()
    {
        CompanyData data = Company("Tennessee", "us-tn");
        data.TaxCodes.Add(OwnerCode("custom:nashville", "TN", ("us-tn", "Tennessee sales tax", 7m), ("us-tn", "Davidson County", 2.25m)));
        data.Invoices.Add(new Invoice { Id = "inv-1", LineItems = [new LineItem { Quantity = 1, UnitPrice = 10m, TaxCodeId = "US:tn-groceries+custom:nashville" }] });

        Assert.True(IntegrationTaxCodes.InUse(data, "custom:nashville"));
    }

    [Fact]
    public void Tennessee_GrocerySale_WithTheOwnersCodeGone_TakesTheFoodRateAlone()
    {
        CompanyData data = Company("Tennessee", "us-tn");

        ResolvedTaxCode code = new TaxCodeCatalog(data, Rules).Resolve("US:tn-groceries+custom:gone", Date)!;

        Assert.Equal("US:tn-groceries+custom:gone", code.Id);
        Assert.Equal(4m, code.Percent);
    }

    // Comptroller publication 96-280: food products are not subject to Texas sales and use tax, state or local.
    [Fact]
    public void Texas_Groceries_OweNothing_EvenWithTheOwnersLocalCode()
    {
        CompanyData data = Company("Texas", "us-tx");
        data.TaxCodes.Add(OwnerCode("custom:dallas", "TX", ("us-tx", "Sales tax", 8.25m)));

        TaxChoice choice = Sale(data, AddProduct(data, "groceries"));

        Assert.Equal("US:tx-groceries", choice.CodeId);
        Assert.Equal(0.00m, TaxOn(data, choice.CodeId, 100m));
    }

    // Minn. Stat. 297A.67 subd. 8: clothing is exempt.
    [Fact]
    public void Minnesota_Clothing_IsExempt()
    {
        CompanyData data = Company("Minnesota", "us-mn");
        data.TaxCodes.Add(OwnerCode("custom:minneapolis", "MN", ("us-mn", "Sales tax", 8.025m)));

        TaxChoice choice = Sale(data, AddProduct(data, "clothing", 300m));

        Assert.Equal("US:mn-clothing", choice.CodeId);
        Assert.Equal(0.00m, TaxOn(data, choice.CodeId, 300m));
    }

    // Publication 718-C: clothing and footwear under $110 an item are exempt from the 4% state tax; local tax applies where the locality has not exempted it.
    [Theory]
    [InlineData(50, "US:ny-clothing+custom:buffalo", 4.75)]
    [InlineData(109.99, "US:ny-clothing+custom:buffalo", 4.75)]
    [InlineData(110, "custom:buffalo", 8.75)]
    [InlineData(250, "custom:buffalo", 8.75)]
    public void NewYork_Clothing_UnderOneHundredTen_KeepsOnlyTheLocalRate(decimal price, string expectedCode, decimal expectedPercent)
    {
        CompanyData data = Company("New York", "us-ny");
        data.TaxCodes.Add(OwnerCode("custom:buffalo", "NY", ("us-ny", "New York State", 4m), ("us-ny", "Erie County", 4.75m)));

        TaxChoice choice = Sale(data, AddProduct(data, "clothing", price));

        Assert.Equal(expectedCode, choice.CodeId);
        Assert.Equal(expectedPercent, new TaxCodeCatalog(data, Rules).Resolve(choice.CodeId, Date)!.Percent);
    }

    // MA DOR sales and use tax guide: clothing is exempt up to $175 an item, and the excess is taxed at 6.25% (a $200 suit owes $1.56).
    [Theory]
    [InlineData(1, 200, "1.56")]
    [InlineData(2, 200, "3.13")]
    [InlineData(3, 80, "0")]
    public void Massachusetts_Clothing_IsTaxedOnlyAboveOneHundredSeventyFiveAnItem(int quantity, int price, string expected)
    {
        CompanyData data = Company("Massachusetts", "us-ma");
        var catalog = new TaxCodeCatalog(data, Rules);
        TaxChoice choice = Sale(data, AddProduct(data, "clothing", price));
        var lines = new List<LineItem> { new() { Quantity = quantity, UnitPrice = price, TaxCodeId = choice.CodeId } };

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, id => catalog.Resolve(id, Date), pricesIncludeTax: false);

        Assert.Equal("US:ma-clothing", choice.CodeId);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), TaxPartMath.Tax(parts));
    }

    // NH DRA: the 8.5% Meals and Rooms (Rentals) Tax applies to restaurant meals; New Hampshire has no general sales tax.
    [Fact]
    public void NewHampshire_RestaurantMeals_TakeTheMealsTax_OnceRegistered_AndOtherSalesStayUntaxed()
    {
        CompanyData data = Company("New Hampshire", "us-nh");

        TaxChoice meal = Sale(data, AddProduct(data, "restaurantMeals"));
        TaxChoice other = Sale(data, AddProduct(data, "standard"));

        Assert.Equal("US:nh-restaurant-meals", meal.CodeId);
        Assert.Equal("us-nh", meal.OwedToAgencyId);
        Assert.Equal(8.50m, TaxOn(data, meal.CodeId, 100m));
        Assert.Equal("US:none", other.CodeId);
    }

    [Fact]
    public void NewHampshire_RestaurantMeals_StayUntaxed_WithoutTheRegistration()
    {
        CompanyData data = Company("New Hampshire");

        Assert.Equal("US:none", Sale(data, AddProduct(data, "restaurantMeals")).CodeId);
    }

    [Fact]
    public void ExemptGroceries_InAStateWithoutARegistration_TakeNoTax_MarkedUnregistered()
    {
        CompanyData data = Company("Texas", "us-tx");
        data.Customers.Add(new Customer { Id = "cus-la", Address = new Address { Country = "United States", State = "California" } });

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, Rules), Rules)
            .ForSale(new SaleContext(Date, "cus-la", AddProduct(data, "groceries"), false));

        Assert.Equal("US:none", choice.CodeId);
        Assert.True(choice.Unregistered);
        Assert.Equal("CA", choice.Place.Region);
    }

    [Fact]
    public void ExemptGroceries_InTheRegisteredState_TakeTheStatesExemptCode()
    {
        CompanyData data = Company("New York", "us-ny");

        TaxChoice choice = Sale(data, AddProduct(data, "groceries"));

        Assert.Equal("US:ny-groceries", choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    // Publication 718-C: the $110 limit is on the price the item is sold for.
    [Theory]
    [InlineData(95, 150, "custom:buffalo")]
    [InlineData(150, 95, "US:ny-clothing+custom:buffalo")]
    [InlineData(0, null, "custom:buffalo")]
    [InlineData(0, 50, "US:ny-clothing+custom:buffalo")]
    public void NewYork_Clothing_GoesByTheLinesOwnPrice(int listPrice, int? linePrice, string expectedCode)
    {
        CompanyData data = Company("New York", "us-ny");
        data.TaxCodes.Add(OwnerCode("custom:buffalo", "NY", ("us-ny", "New York State", 4m), ("us-ny", "Erie County", 4.75m)));
        string productId = AddProduct(data, "clothing", listPrice);

        TaxChoice choice = TaxCodeChooser.ForSaleLine(data, Rules, Date, null, productId, unitPrice: linePrice);

        Assert.Equal(expectedCode, choice.CodeId);
    }

    // Publication 718-C Part 1: clothing under $110 in New York City and ten counties is free of state and local tax, MCTD included.
    [Fact]
    public void NewYork_Clothing_InALocalityThatExemptsIt_CarriesNoTax()
    {
        CompanyData data = Company("New York", "us-ny");
        data.Settings.Company.SalesTaxRegistrations[0].Options = ["clothing-exempt-locally"];
        data.TaxCodes.Add(OwnerCode("custom:nyc", "NY", ("us-ny", "New York State", 4m), ("us-ny", "New York City and MCTD", 4.875m)));

        TaxChoice under = Sale(data, AddProduct(data, "clothing", 50m));
        TaxChoice children = Sale(data, AddProduct(data, "childrensClothing", 50m));
        TaxChoice over = Sale(data, AddProduct(data, "clothing", 150m));

        Assert.Equal("US:ny-clothing", under.CodeId);
        Assert.Equal(0.00m, TaxOn(data, under.CodeId, 50m));
        Assert.Equal("US:ny-childrens-clothing", children.CodeId);
        Assert.Equal("custom:nyc", over.CodeId);
        Assert.Equal(13.31m, TaxOn(data, over.CodeId, 150m));
    }

    // TN Sales and Use Tax Manual: food carries the 4% state rate plus the local rate, here 2.75% above Tennessee's 7%.
    [Fact]
    public void Tennessee_OwnersCodeOwedToTheirOwnAgency_AddsOnlyWhatLiesAboveTheStateRate()
    {
        CompanyData data = Company("Tennessee", "us-tn");
        data.TaxCodes.Add(OwnerCode("custom:memphis", "TN", ("custom:abc", "Sales tax", 9.75m)));

        ResolvedTaxCode code = new TaxCodeCatalog(data, Rules).Resolve("US:tn-groceries+custom:memphis", Date)!;

        Assert.Equal(6.75m, code.Percent);
        Assert.Equal(2.75m, code.Parts.Single(p => p.PartId != "us-tn-groceries").Percent);
    }
}
