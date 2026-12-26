using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ArRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("AR");

    private static decimal Tax(string codeId, decimal amountBeforeTax, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"AR has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amountBeforeTax * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(string codeId)
    {
        CodePartRule part = Assert.Single(Rules.Code(codeId)!.Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Argentina";
        data.Settings.Company.ProvinceState = "Buenos Aires";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-iva", Country = "AR", AgencyId = "ar-arca", Frequency = SalesTaxFrequency.Monthly, FilingMethodId = "cuit-2-3", IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("AR");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country, State = state }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static string AddSupplier(CompanyData data, string country)
    {
        var supplier = new Supplier { Id = "sup-" + (data.Suppliers.Count + 1), Address = new Address { Country = country } };
        data.Suppliers.Add(supplier);
        return supplier.Id;
    }

    [Fact(DisplayName = "Ley IVA art. 28: an ARS 1,000.00 sale takes IVA at 21%, ARS 210.00, owed to ARCA")]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("ar-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal("ar-arca", Rules.Part("ar-iva")!.AgencyId);
        Assert.Equal(210.00m, Tax("standard", 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Ley IVA art. 28, by hand: 21% of ARS 1,234.56 is 259.2576, rounded to ARS 259.26")]
    public void StandardSale_Rounds()
    {
        Assert.Equal(259.26m, Tax("standard", 1234.56m, SaleDate));
    }

    [Fact(DisplayName = "Resolución SIyC 4/2025 art. 2 b and Ley IVA art. 28, by hand: a shown price of ARS 121.00 is final and holds ARS 21.00 of IVA")]
    public void TaxIncludedPrice()
    {
        decimal rate = Rules.Part("ar-iva")!.PercentOn(SaleDate)!.Value;
        decimal beforeTax = Math.Round(121.00m / (1 + rate / 100m), 2, MidpointRounding.AwayFromZero);

        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal(100.00m, beforeTax);
        Assert.Equal(21.00m, 121.00m - beforeTax);
    }

    [Fact(DisplayName = "Ley IVA art. 28 as substituted by Ley 25.063: 21% has effect from 1 January 1999")]
    public void GeneralRate_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("ar-iva")!;

        Assert.Null(part.PercentOn(new DateTime(1998, 12, 31)));
        Assert.Equal(21m, part.PercentOn(new DateTime(1999, 1, 1)));
        Assert.Equal(21m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "Ley IVA art. 28, Infoleg note on Decreto 2312/2002: 19% from 18 November 2002 to 17 January 2003, both inclusive")]
    public void GeneralRate_Decreto2312Window()
    {
        TaxPartRule part = Rules.Part("ar-iva")!;

        Assert.Equal(21m, part.PercentOn(new DateTime(2002, 11, 17)));
        Assert.Equal(19m, part.PercentOn(new DateTime(2002, 11, 18)));
        Assert.Equal(19m, part.PercentOn(new DateTime(2003, 1, 17)));
        Assert.Equal(21m, part.PercentOn(new DateTime(2003, 1, 18)));
        Assert.Equal(190.00m, Tax("standard", 1000.00m, new DateTime(2002, 12, 1)));
    }

    [Fact(DisplayName = "Ley IVA art. 28: the reduced rate is 50% of the general rate, 10.5%, ARS 105.00 on ARS 1,000.00")]
    public void ReducedRate()
    {
        TaxCodeRule code = Rules.Code("reduced")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.False(code.IsDefault);
        Assert.Equal("ar-iva-reduced", Assert.Single(code.Parts).PartId);
        Assert.Equal("ar-arca", Rules.Part("ar-iva-reduced")!.AgencyId);
        Assert.Equal(105.00m, Tax("reduced", 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Ley IVA art. 28, by hand: 10.5% of ARS 333.33 is 34.999965, rounded to ARS 35.00")]
    public void ReducedRate_Rounds()
    {
        Assert.Equal(35.00m, Tax("reduced", 333.33m, SaleDate));
    }

    [Fact(DisplayName = "Ley IVA art. 28, Infoleg note on Decreto 2312/2002: the reduced rate is 50% of 19%, 9.5%, from 18 November 2002 to 17 January 2003")]
    public void ReducedRate_Decreto2312Window()
    {
        TaxPartRule part = Rules.Part("ar-iva-reduced")!;

        Assert.Null(part.PercentOn(new DateTime(1998, 12, 31)));
        Assert.Equal(10.5m, part.PercentOn(new DateTime(1999, 1, 1)));
        Assert.Equal(10.5m, part.PercentOn(new DateTime(2002, 11, 17)));
        Assert.Equal(9.5m, part.PercentOn(new DateTime(2002, 11, 18)));
        Assert.Equal(9.5m, part.PercentOn(new DateTime(2003, 1, 17)));
        Assert.Equal(10.5m, part.PercentOn(new DateTime(2003, 1, 18)));
    }

    [Fact(DisplayName = "Ley IVA art. 28 inc. h: passenger transport in the country takes the reduced rate")]
    public void ReducedRate_PassengerTransport()
    {
        Assert.Equal("passengerTransport", Rules.Code("reduced")!.ProductKind);
    }

    [Fact(DisplayName = "Ley IVA art. 28, second paragraph: gas, electricity, water and telecoms for a registered business take 27%, ARS 270.00 on ARS 1,000.00, claimed in full")]
    public void UtilitiesRate()
    {
        TaxCodeRule code = Rules.Code("utilities")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.False(code.IsDefault);
        Assert.Equal("phone", code.PurchaseKind);
        Assert.Equal("ar-iva-utilities", Assert.Single(code.Parts).PartId);
        Assert.Equal(27m, Rules.Part("ar-iva-utilities")!.PercentOn(new DateTime(1999, 1, 1)));
        Assert.Null(Rules.Part("ar-iva-utilities")!.PercentOn(new DateTime(1998, 12, 31)));
        Assert.Equal(270.00m, Tax("utilities", 1000.00m, SaleDate));
        Assert.Equal(1m, Share("utilities"));
    }

    [Theory(DisplayName = "Ley IVA art. 7 inc. a and inc. h points 3 and 22: books, newspapers, official-curriculum schooling and home rent are exempt")]
    [InlineData("exempt", null)]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("education", "education")]
    [InlineData("residential-rent", "residentialRent")]
    public void ExemptCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Ley IVA arts. 8 inc. d and 43: exports are exempt and the exporter still claims the IVA on its purchases (zero-rated)")]
    public void ExportCode()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact(DisplayName = "Ley IVA art. 12 inc. a point 3 (art. 3 inc. e points 1 and 2): no claim for restaurants and hotels, so ARS 2,100.00 on a ARS 10,000.00 bill is a cost")]
    public void MealsPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Code("meals")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("meals", code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal("ar-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share("meals"));
        Assert.Equal(2100.00m, Tax("meals", 10000.00m, SaleDate));
    }

    [Fact(DisplayName = "Ley IVA art. 12 inc. a point 1: a car's credit is capped at the IVA on ARS 20,000 (ARS 4,200 at 21%), so the ARS 6,300,000.00 on a ARS 30,000,000.00 car is a cost")]
    public void VehiclesPurchase_CreditCapped()
    {
        TaxCodeRule code = Rules.Code("vehicles")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("vehicles", code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal("ar-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share("vehicles"));
        Assert.Equal(6300000.00m, Tax("vehicles", 30000000.00m, SaleDate));
        Assert.Equal(4200.00m, Tax("vehicles", 20000.00m, SaleDate));
    }

    [Fact(DisplayName = "Ley IVA art. 12 inc. a: IVA billed on purchases linked to taxed sales is claimed in full")]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Share("standard"));
        Assert.Equal(1m, Share("reduced"));
    }

    [Fact(DisplayName = "Ley IVA arts. 1 inc. d and 12, ARCA calendar RG 549: IVA on services from abroad is paid within 10 working days outside the return and claimed the next month, so no same-return reverse charge")]
    public void ImportedServices_NotOnTheReturn()
    {
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.ReverseCharge);
        Assert.Null(Rules.Code("export")!.InvoiceNote);
    }

    [Fact(DisplayName = "Ley IVA art. 1 inc. d and RG 549: a service bought from abroad starts with no tax on the purchase")]
    public void Purchase_ServiceFromAbroad()
    {
        CompanyData data = Company();
        string supplier = AddSupplier(data, "Zedland");

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, true));

        Assert.Equal("AR:none", choice.CodeId);
    }

    [Theory(DisplayName = "Ley IVA art. 1 inc. a and b and art. 28: a sale in Argentina, in the home province or another, takes 21%")]
    [InlineData("Buenos Aires")]
    [InlineData("Córdoba")]
    public void Sale_InArgentina_TakesIva(string province)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Argentina", province);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("AR:standard", choice.CodeId);
        Assert.Equal("AR", choice.Place.Country);
        Assert.Equal("ar-arca", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact(DisplayName = "Ley IVA art. 28 inc. h: a passenger trip sold in Argentina starts with the reduced code")]
    public void Sale_PassengerTransport_Reduced()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Argentina", "Buenos Aires");
        data.Products.Add(new Product { Id = "prd-1", Name = "Pasaje", TaxKind = "passengerTransport" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", true));

        Assert.Equal("AR:reduced", choice.CodeId);
    }

    [Theory(DisplayName = "Ley IVA art. 8 inc. d: goods sent to a business or a consumer abroad are an export")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_GoodsAbroad_IsAnExport(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("AR:export", choice.CodeId);
        Assert.Equal("AR", choice.Place.Country);
    }

    [Theory(DisplayName = "Ley IVA art. 1 inc. b, second paragraph: services used abroad, by a business or a consumer, get the export treatment of art. 43")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_ServicesAbroad_IsAnExport(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("AR:export", choice.CodeId);
        Assert.Equal("AR", choice.Place.Country);
    }

    [Theory(DisplayName = "Ley IVA arts. 12 inc. a points 1 and 3 and 28: restaurant meals, cars and phone bills bought in Argentina start with their own codes")]
    [InlineData("meals", "Meals", "AR:meals")]
    [InlineData("vehicles", "Vehicles", "AR:vehicles")]
    [InlineData("phone", "Phone", "AR:utilities")]
    public void Purchase_KindCodes(string kind, string name, string expected)
    {
        CompanyData data = Company();
        string supplier = AddSupplier(data, "Argentina");
        data.Categories.Add(new Category { Id = "cat-1", Name = name, Type = CategoryType.Expense, PurchaseKind = kind });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, "cat-1", false));

        Assert.Equal(expected, choice.CodeId);
    }

    [Fact(DisplayName = "Ley IVA art. 1 inc. c, d and e and the article after art. 27: imports pay at customs, a registered buyer pays on services from abroad, and a consumer's digital services are collected through the payment")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Null(place.BusinessServicesAbroadCode);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Ley IVA art. 36: every taxable person registers, with no sales threshold in the law")]
    public void NoThreshold()
    {
        Assert.Empty(Rules.Thresholds);
    }

    [Fact(DisplayName = "Ley IVA art. 27 and ARCA IVA Simple: one monthly return to ARCA, in pesos")]
    public void Agency()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("ar-arca", agency.Id);
        Assert.Equal("ARS", agency.Currency);
        Assert.Equal("ARS", Rules.Currency);
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(["cuit-0-1", "cuit-2-3", "cuit-4-5", "cuit-6-7", "cuit-8-9"], agency.FilingMethods);
    }

    [Theory(DisplayName = "ARCA Agenda de Vencimientos 2027: due dates go by the last digit of the CUIT, in pairs")]
    [InlineData("cuit-0-1", "CUIT ending in 0 or 1")]
    [InlineData("cuit-2-3", "CUIT ending in 2 or 3")]
    [InlineData("cuit-4-5", "CUIT ending in 4 or 5")]
    [InlineData("cuit-6-7", "CUIT ending in 6 or 7")]
    [InlineData("cuit-8-9", "CUIT ending in 8 or 9")]
    public void FilingMethods_ByCuitEnding(string id, string name)
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == id);

        Assert.Equal(name, method.Name);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
        Assert.Empty(method.Rates);
    }

    [Fact(DisplayName = "ARCA Agenda de Vencimientos 2027: CUIT 0 or 1 is never later than another ending, so it is the default; Ley IVA art. 5 taxes at delivery or invoice, so no cash basis")]
    public void DefaultMethod()
    {
        Assert.Equal("cuit-0-1", Rules.FilingMethods.Single(m => m.IsDefault).Id);
        Assert.Equal(5, Rules.FilingMethods.Count);
        Assert.DoesNotContain(Rules.FilingMethods, m => m.CashBasisAllowed);
    }

    // Every row of ARCA's 2027 calendar, "Registración y presentación del Libro de IVA Digital" for Responsables inscriptos (arca-agenda-vencimientos-iva-2027.txt).
    [Theory(DisplayName = "ARCA Agenda de Vencimientos 2027, Libro de IVA Digital: the monthly return and payment date by CUIT ending")]
    [InlineData(2026, 12, "cuit-0-1", 2027, 1, 18)]
    [InlineData(2026, 12, "cuit-2-3", 2027, 1, 19)]
    [InlineData(2026, 12, "cuit-4-5", 2027, 1, 20)]
    [InlineData(2026, 12, "cuit-6-7", 2027, 1, 21)]
    [InlineData(2026, 12, "cuit-8-9", 2027, 1, 22)]
    [InlineData(2027, 1, "cuit-0-1", 2027, 2, 18)]
    [InlineData(2027, 1, "cuit-2-3", 2027, 2, 19)]
    [InlineData(2027, 1, "cuit-4-5", 2027, 2, 22)]
    [InlineData(2027, 1, "cuit-6-7", 2027, 2, 23)]
    [InlineData(2027, 1, "cuit-8-9", 2027, 2, 24)]
    [InlineData(2027, 2, "cuit-0-1", 2027, 3, 18)]
    [InlineData(2027, 2, "cuit-2-3", 2027, 3, 19)]
    [InlineData(2027, 2, "cuit-4-5", 2027, 3, 22)]
    [InlineData(2027, 2, "cuit-6-7", 2027, 3, 23)]
    [InlineData(2027, 2, "cuit-8-9", 2027, 3, 29)]
    [InlineData(2027, 3, "cuit-0-1", 2027, 4, 19)]
    [InlineData(2027, 3, "cuit-2-3", 2027, 4, 20)]
    [InlineData(2027, 3, "cuit-4-5", 2027, 4, 21)]
    [InlineData(2027, 3, "cuit-6-7", 2027, 4, 22)]
    [InlineData(2027, 3, "cuit-8-9", 2027, 4, 23)]
    [InlineData(2027, 4, "cuit-0-1", 2027, 5, 18)]
    [InlineData(2027, 4, "cuit-2-3", 2027, 5, 19)]
    [InlineData(2027, 4, "cuit-4-5", 2027, 5, 20)]
    [InlineData(2027, 4, "cuit-6-7", 2027, 5, 21)]
    [InlineData(2027, 4, "cuit-8-9", 2027, 5, 24)]
    [InlineData(2027, 5, "cuit-0-1", 2027, 6, 18)]
    [InlineData(2027, 5, "cuit-2-3", 2027, 6, 22)]
    [InlineData(2027, 5, "cuit-4-5", 2027, 6, 23)]
    [InlineData(2027, 5, "cuit-6-7", 2027, 6, 24)]
    [InlineData(2027, 5, "cuit-8-9", 2027, 6, 25)]
    [InlineData(2027, 6, "cuit-0-1", 2027, 7, 19)]
    [InlineData(2027, 6, "cuit-2-3", 2027, 7, 20)]
    [InlineData(2027, 6, "cuit-4-5", 2027, 7, 21)]
    [InlineData(2027, 6, "cuit-6-7", 2027, 7, 22)]
    [InlineData(2027, 6, "cuit-8-9", 2027, 7, 23)]
    [InlineData(2027, 7, "cuit-0-1", 2027, 8, 18)]
    [InlineData(2027, 7, "cuit-2-3", 2027, 8, 19)]
    [InlineData(2027, 7, "cuit-4-5", 2027, 8, 20)]
    [InlineData(2027, 7, "cuit-6-7", 2027, 8, 23)]
    [InlineData(2027, 7, "cuit-8-9", 2027, 8, 24)]
    [InlineData(2027, 8, "cuit-0-1", 2027, 9, 20)]
    [InlineData(2027, 8, "cuit-2-3", 2027, 9, 21)]
    [InlineData(2027, 8, "cuit-4-5", 2027, 9, 22)]
    [InlineData(2027, 8, "cuit-6-7", 2027, 9, 23)]
    [InlineData(2027, 8, "cuit-8-9", 2027, 9, 24)]
    [InlineData(2027, 9, "cuit-0-1", 2027, 10, 18)]
    [InlineData(2027, 9, "cuit-2-3", 2027, 10, 19)]
    [InlineData(2027, 9, "cuit-4-5", 2027, 10, 20)]
    [InlineData(2027, 9, "cuit-6-7", 2027, 10, 21)]
    [InlineData(2027, 9, "cuit-8-9", 2027, 10, 22)]
    [InlineData(2027, 10, "cuit-0-1", 2027, 11, 18)]
    [InlineData(2027, 10, "cuit-2-3", 2027, 11, 19)]
    [InlineData(2027, 10, "cuit-4-5", 2027, 11, 22)]
    [InlineData(2027, 10, "cuit-6-7", 2027, 11, 23)]
    [InlineData(2027, 10, "cuit-8-9", 2027, 11, 24)]
    [InlineData(2027, 11, "cuit-0-1", 2027, 12, 20)]
    [InlineData(2027, 11, "cuit-2-3", 2027, 12, 21)]
    [InlineData(2027, 11, "cuit-4-5", 2027, 12, 22)]
    [InlineData(2027, 11, "cuit-6-7", 2027, 12, 23)]
    [InlineData(2027, 11, "cuit-8-9", 2027, 12, 24)]
    public void MonthlyDue_ByCuitEnding(int y, int m, string method, int dy, int dm, int dd)
    {
        var periodEnd = new DateTime(y, m, DateTime.DaysInMonth(y, m));

        Assert.Equal(new DateTime(dy, dm, dd), SalesTaxDueDates.For(Rules, "ar-arca", periodEnd, SalesTaxFrequency.Monthly, null, method));
    }

    [Fact(DisplayName = "ARCA Agenda de Vencimientos 2027: a registration for CUIT 2 or 3 has its March 2027 return due 20 April 2027")]
    public void RegistrationDue()
    {
        TaxRegistration reg = Company().Settings.Company.SalesTaxRegistrations.Single();

        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(reg, new DateTime(2027, 3, 31), SalesTaxTestRules.Service("AR")));
    }

    [Fact]
    public void RulesAreValid()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact]
    public void Argentina_IsReady()
    {
        string folder = Path.Combine(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(folder, "tools", "ArgoBooks.SalesTaxRules")))
        {
            folder = Directory.GetParent(folder)!.FullName;
        }

        (string Country, string Name, string State, string? Reason) status =
            SalesTaxRulesAssembler.Status(Path.Combine(folder, "tools", "ArgoBooks.SalesTaxRules", "Countries", "AR"));

        Assert.Equal("AR", status.Country);
        Assert.Equal("ready", status.State);
    }
}
