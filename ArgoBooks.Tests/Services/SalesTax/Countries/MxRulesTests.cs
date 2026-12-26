using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class MxRulesTests
{
    private static readonly DateTime SaleDate = new(2026, 11, 16);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("MX");

    private static decimal Tax(string codeId, decimal amountBeforeTax, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"MX has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amountBeforeTax * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(string codeId)
    {
        CodePartRule part = Assert.Single(Rules.Code(codeId)!.Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "mx-sat", periodEnd, frequency);

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Mexico";
        data.Settings.Company.ProvinceState = "Jalisco";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-1", Country = "MX", AgencyId = "mx-sat", Frequency = SalesTaxFrequency.Monthly, IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("MX");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country, State = state }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    [Fact(DisplayName = "LIVA art. 1o p.1: a MXN 1,000.00 sale takes IVA at 16%, MXN 160.00, owed to the SAT")]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("iva")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("mx-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal("mx-sat", Rules.Part("mx-iva")!.AgencyId);
        Assert.Equal(160.00m, Tax("iva", 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "LIVA art. 1o.-C IV p.4: tax in an amount collected is found by dividing by 1.16, so MXN 116.00 holds MXN 16.00")]
    public void TaxIncludedAmount_DividesBy116()
    {
        decimal rate = Rules.Part("mx-iva")!.PercentOn(SaleDate)!.Value;
        decimal beforeTax = Math.Round(116.00m / (1 + rate / 100m), 2, MidpointRounding.AwayFromZero);

        Assert.Equal(100.00m, beforeTax);
        Assert.Equal(16.00m, 116.00m - beforeTax);
    }

    [Fact(DisplayName = "LIVA p.116: the 16% general rate starts on 1 January 2010")]
    public void GeneralRate_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("mx-iva")!;

        Assert.Null(part.PercentOn(new DateTime(2009, 12, 31)));
        Assert.Equal(16m, part.PercentOn(new DateTime(2010, 1, 1)));
        Assert.Equal(16m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Theory(DisplayName = "Decretos DOF 31-12-2018 art. Décimo Primero and DOF 30-12-2020 art. Décimo: the border regions' 50% credit leaves 8%, MXN 80.00 on MXN 1,000.00")]
    [InlineData("border-north", "mx-iva-north")]
    [InlineData("border-south", "mx-iva-south")]
    public void BorderRegionSale(string codeId, string partId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.False(code.IsDefault);
        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
        Assert.Equal("mx-sat", Rules.Part(partId)!.AgencyId);
        Assert.Equal(80.00m, Tax(codeId, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Decreto DOF 31-12-2018 transitorio Primero: the northern border 8% starts on 1 January 2019")]
    public void NorthernBorder_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("mx-iva-north")!;

        Assert.Null(part.PercentOn(new DateTime(2018, 12, 31)));
        Assert.Equal(8m, part.PercentOn(new DateTime(2019, 1, 1)));
    }

    [Fact(DisplayName = "Decreto DOF 30-12-2020 transitorio Primero: the southern border 8% starts on 1 January 2021")]
    public void SouthernBorder_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("mx-iva-south")!;

        Assert.Null(part.PercentOn(new DateTime(2020, 12, 31)));
        Assert.Equal(8m, part.PercentOn(new DateTime(2021, 1, 1)));
    }

    [Theory(DisplayName = "Decreto DOF 31-12-2025 arts. Primero and Segundo: the border credit is in force until 31 December 2026, then LIVA art. 1o's 16% applies")]
    [InlineData("mx-iva-north")]
    [InlineData("mx-iva-south")]
    public void BorderRate_EndsWithTheDecree(string partId)
    {
        TaxPartRule part = Rules.Part(partId)!;

        Assert.Equal(8m, part.PercentOn(new DateTime(2026, 12, 31)));
        Assert.Equal(16m, part.PercentOn(new DateTime(2027, 1, 1)));
        Assert.Equal(160.00m, Tax(partId == "mx-iva-north" ? "border-north" : "border-south", 1000.00m, new DateTime(2027, 1, 1)));
    }

    [Theory(DisplayName = "LIVA art. 2o.-A p.5 to p.7: food, patent medicines, exports and the plain 0% code are zero-rated")]
    [InlineData("zero", null)]
    [InlineData("groceries", "groceries")]
    [InlineData("medicine", "medicine")]
    [InlineData("export", null)]
    public void ZeroRatedCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "LIVA art. 29 p.40: exports are 0% and only a sale code")]
    public void ExportCode()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.False(code.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Theory(DisplayName = "LIVA arts. 9o p.20, 15 p.22 to p.25 and 20 p.36: these supplies pay no IVA")]
    [InlineData("exempt", null)]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("land", "land")]
    [InlineData("residential-rent", "residentialRent")]
    [InlineData("education", "education")]
    [InlineData("medical", "healthcare")]
    [InlineData("interest", "financialServices")]
    public void ExemptCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "LIVA art. 5o I p.9 and LISR art. 28 XX p.48: 8.5% of restaurant meals is deductible, so MXN 13.60 of MXN 160.00 IVA is claimable")]
    public void Meals_EightPointFivePercentClaimable()
    {
        TaxCodeRule code = Rules.Code("meals")!;
        decimal tax = Tax("meals", 1000.00m, SaleDate);
        decimal claimable = Math.Round(tax * Share("meals"), 2, MidpointRounding.AwayFromZero);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("meals", code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal(0.085m, Share("meals"));
        Assert.Equal(160.00m, tax);
        Assert.Equal(13.60m, claimable);
        Assert.Equal(146.40m, tax - claimable);
    }

    [Theory(DisplayName = "LIVA art. 5o I p.9 and LISR art. 28 III and IV p.45: gifts, hospitality and entertainment are not deductible, so none of their IVA is claimable")]
    [InlineData("entertainment")]
    [InlineData("gifts")]
    public void NotDeductible_NothingClaimable(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("mx-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share(code.Id));
        Assert.Equal(160.00m, Tax(code.Id, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "LIVA arts. 24 V p.37, 26 IV p.39 and 5o.-D p.18: a business self-assesses 16% on services from abroad, MXN 800.00 on MXN 5,000.00, and claims it back")]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal("reverse-charge", code.Id);
        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("mx-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(1m, Share(code.Id));
        Assert.Equal(800.00m, Tax(code.Id, 5000.00m, SaleDate));
        Assert.Null(code.InvoiceNote);
    }

    [Theory(DisplayName = "LIVA arts. 10 p.21 and 16 p.26: a sale in Mexico, at home or to another state, takes 16%")]
    [InlineData("Jalisco")]
    [InlineData("Nuevo León")]
    public void Sale_InMexico_TakesIva(string state)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Mexico", state);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("MX:iva", choice.CodeId);
        Assert.Equal("MX", choice.Place.Country);
        Assert.Equal("mx-sat", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact(DisplayName = "LIVA art. 2o.-A I b p.5: food sold in Mexico is 0%")]
    public void Sale_Groceries_ZeroRated()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Mexico", "Jalisco");
        data.Products.Add(new Product { Id = "prd-1", Name = "Tortillas", TaxKind = "groceries" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("MX:groceries", choice.CodeId);
    }

    [Fact(DisplayName = "LIVA art. 2o.-A I last paragraph p.7: prepared food for eating in, taking away or delivery is 16%")]
    public void Sale_RestaurantMeals_TakeIva()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Mexico", "Jalisco");
        data.Products.Add(new Product { Id = "prd-1", Name = "Tacos", TaxKind = "restaurantMeals" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("MX:iva", choice.CodeId);
    }

    [Theory(DisplayName = "LIVA arts. 2o.-A IV and 29 I p.40: goods exported to a business or a consumer are 0%")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_GoodsAbroad_IsAnExport(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("MX:export", choice.CodeId);
        Assert.Equal("MX", choice.Place.Country);
    }

    [Theory(DisplayName = "LIVA art. 16 p.26: a service a Mexican resident performs in Mexico takes 16% for a business or a consumer abroad; only art. 29 IV p.41 services are exports")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_ServicesAbroad_TakeIva(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("MX:iva", choice.CodeId);
        Assert.Equal("MX", choice.Place.Country);
    }

    [Fact(DisplayName = "LIVA art. 24 V p.37: a service bought from abroad starts with the self-assessed IVA code")]
    public void Purchase_ServiceFromAbroad()
    {
        CompanyData data = Company();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "Zedland" } };
        data.Suppliers.Add(supplier);

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true));

        Assert.Equal("MX:reverse-charge", choice.CodeId);
    }

    [Fact(DisplayName = "LIVA arts. 10 p.21, 16 p.26 and 18-B to 18-D p.28 to p.29: foreign sellers owe IVA only on digital services; goods pay it at customs, business buyers self-assess")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("iva", place.BusinessServicesAbroadCode);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "CFF art. 27 A I p.47 and LIVA art. 18-D I p.29: registration has no sales threshold")]
    public void NoThreshold()
    {
        Assert.Empty(Rules.Thresholds);
    }

    [Fact(DisplayName = "LIVA arts. 5o.-D and 5o.-F p.18: monthly returns, and quarterly ones for small residential landlords")]
    public void Agency()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("mx-sat", agency.Id);
        Assert.Equal("MXN", agency.Currency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(1, agency.DefaultYearStartMonth);
        Assert.Equal(["regular"], agency.FilingMethods);
    }

    [Fact(DisplayName = "LIVA art. 5o.-D p.18: a month's return is due on the 17th of the next month")]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 2, 17), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 6, 17), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 5, 31)));
        Assert.Equal(new DateTime(2028, 1, 17), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "LIVA art. 5o.-F p.18: a quarter's return is due on the 17th of the month after the quarter")]
    public void DueDates_Quarterly()
    {
        Assert.Equal(new DateTime(2027, 4, 17), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 10, 17), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2028, 1, 17), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "LIVA arts. 1o.-B p.3, 11 p.21 and 5o.-E p.18: IVA is counted when paid, and there is no simplified scheme")]
    public void FilingMethods()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", method.Id);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.True(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "LFPC art. 7 BIS p.3: prices shown to consumers include taxes")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("MXN", Rules.Currency);
    }

    [Fact(DisplayName = "Decreto DOF 31-12-2025: the file is reviewed when the border credit's term ends")]
    public void ReviewDates()
    {
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 1, 1), Rules.ReviewBy);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
