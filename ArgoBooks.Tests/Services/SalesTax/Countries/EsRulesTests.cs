using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class EsRulesTests
{
    private const string Aeat = "es-aeat";

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 20));

    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("ES");

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount, DateTime? date = null)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"ES has no code {codeId}.");
        return code.Parts.Select(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            decimal tax = Math.Round(amount * part.PercentOn(date ?? SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
            return (part.Id, part.AgencyId, tax);
        }).ToList();
    }

    private static decimal Percent(string codeId, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Rules.Part(p.PartId)!.PercentOn(date)!.Value);

    private static decimal Share(string codeId, string partId) =>
        Rules.Code(codeId)!.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, Aeat, periodEnd, frequency);

    private static CompanyData SpanishCompany()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Spain";
        data.Settings.Company.ProvinceState = "Madrid";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = Guid.NewGuid().ToString("N"), Country = "ES", AgencyId = Aeat, IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("ES");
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

    [Fact]
    public void FileBasics()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
        // TRLGDCU art. 20.1.c: "el precio final completo, incluidos los impuestos".
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        // RDL 43/2026 starts the annual return regime on 2027-01-01, the next announced change.
        Assert.Equal(new DateTime(2027, 1, 1), Rules.ReviewBy);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact(DisplayName = "Standard sale: Manual IVA 2026 p.289 (7), 55,000 x 21% = 11,550")]
    public void StandardSale_ManualExample()
    {
        var part = Assert.Single(Parts("standard", 55000m));

        Assert.Equal(("es-iva", Aeat, 11550.00m), part);
        Assert.True(Rules.Code("standard")!.IsDefault);
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
    }

    [Fact(DisplayName = "Standard sale by hand: LIVA art. 90, 100.00 x 21% = 21.00")]
    public void StandardSale_ByHand()
    {
        Assert.Equal(21.00m, Assert.Single(Parts("standard", 100.00m)).Amount);
    }

    [Theory(DisplayName = "Reduced and super-reduced codes: LIVA art. 91, AEAT Tipos IVA 2026")]
    [InlineData("reduced", "10", "Reduced")]
    [InlineData("food", "10", "Reduced")]
    [InlineData("restaurant", "10", "Reduced")]
    [InlineData("accommodation", "10", "Reduced")]
    [InlineData("passenger-transport", "10", "Reduced")]
    [InlineData("super-reduced", "4", "Reduced")]
    [InlineData("basic-food", "4", "Reduced")]
    [InlineData("books", "4", "Reduced")]
    [InlineData("newspapers", "4", "Reduced")]
    [InlineData("medicine", "4", "Reduced")]
    [InlineData("oils-pasta", "10", "Reduced")]
    public void ReducedCodes(string codeId, string percent, string treatment)
    {
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), Percent(codeId, SaleDate));
        Assert.Equal(Enum.Parse<TaxTreatment>(treatment), Rules.Code(codeId)!.Treatment);
    }

    [Theory(DisplayName = "Product kinds pick the code LIVA art. 91 and art. 20 give them")]
    [InlineData("groceries", "food")]
    [InlineData("restaurantMeals", "restaurant")]
    [InlineData("accommodation", "accommodation")]
    [InlineData("passengerTransport", "passenger-transport")]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("medicine", "medicine")]
    [InlineData("financialServices", "exempt-financial")]
    [InlineData("insurance", "exempt-insurance")]
    [InlineData("education", "exempt-education")]
    [InlineData("healthcare", "exempt-healthcare")]
    [InlineData("residentialRent", "exempt-residential-rent")]
    [InlineData("land", "exempt-land")]
    public void ProductKinds(string kind, string codeId)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind && c.Region == null);
        Assert.Equal(codeId, code.Id);
    }

    [Theory(DisplayName = "Reduced sales by hand: 100.00 x 10% = 10.00; 100.00 x 4% = 4.00")]
    [InlineData("food", "10.00")]
    [InlineData("books", "4.00")]
    public void ReducedSale_ByHand(string codeId, string expected)
    {
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), Assert.Single(Parts(codeId, 100.00m)).Amount);
    }

    [Theory(DisplayName = "Exempt codes: LIVA art. 20, invoice note RD 1619/2012 art. 6.1.j")]
    [InlineData("exempt")]
    [InlineData("exempt-financial")]
    [InlineData("exempt-insurance")]
    [InlineData("exempt-education")]
    [InlineData("exempt-healthcare")]
    [InlineData("exempt-residential-rent")]
    [InlineData("exempt-land")]
    public void ExemptCodes(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal("Operación exenta del IVA", code.InvoiceNote);
    }

    [Fact(DisplayName = "Export: Manual IVA 2026 p.290 (10), sale to Morocco exempt under LIVA art. 21")]
    public void Export()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.Equal("Operación exenta del IVA", code.InvoiceNote);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact(DisplayName = "Car purchase: Manual IVA 2026 p.285, 6,300 IVA, 50% deductible = 3,150")]
    public void Vehicles_HalfClaimable_ManualExample()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "vehicles");
        var part = Assert.Single(Parts(code.Id, 30000m));

        Assert.Equal(6300.00m, part.Amount);
        Assert.Equal(0.5m, Share(code.Id, part.PartId));
        Assert.Equal(3150.00m, Math.Round(part.Amount * Share(code.Id, part.PartId), 2, MidpointRounding.AwayFromZero));
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Fuel for cars: LIVA art. 95.Cuatro.2º, same 50% presumption")]
    public void Fuel_HalfClaimable()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "fuel");
        CodePartRule part = Assert.Single(code.Parts);

        Assert.Equal("es-iva-fuel", part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
        // By hand: 80.00 of fuel on 2027-02-15 at 21% = 16.80, half claimable = 8.40.
        Assert.Equal(16.80m, Assert.Single(Parts(code.Id, 80.00m)).Amount);
    }

    [Theory(DisplayName = "Not claimable at all: LIVA art. 96.Uno.4º and 5º")]
    [InlineData("entertainment")]
    [InlineData("gifts")]
    public void NotClaimable(string purchaseKind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == purchaseKind);
        CodePartRule part = Assert.Single(code.Parts);

        Assert.Equal("es-iva", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
    }

    [Theory(DisplayName = "Meals and travel: 10% under LIVA art. 91.Uno.2, claimable when deductible for income tax (art. 96.Uno.6º)")]
    [InlineData("meals")]
    [InlineData("travel")]
    public void MealsAndTravel(string purchaseKind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == purchaseKind);
        CodePartRule part = Assert.Single(code.Parts);

        Assert.Equal("es-iva-reduced", part.PartId);
        Assert.Equal(1m, part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Reverse charge purchase: Manual IVA 2026 p.289 (4), German carrier 3,000 x 21% = 630")]
    public void ReverseChargePurchase_ManualExample()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;
        var part = Assert.Single(Parts(code.Id, 3000m));

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal(630.00m, part.Amount);
        Assert.Equal(1m, Share(code.Id, part.PartId));
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Reverse charge sale note: RD 1619/2012 art. 6.1.m «inversión del sujeto pasivo»")]
    public void ReverseChargeSale()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Empty(code.Parts);
        Assert.Equal(TaxTreatment.OutOfScope, code.Treatment);
        Assert.Equal("Inversión del sujeto pasivo", code.InvoiceNote);
        Assert.False(code.ForPurchases);
    }

    [Fact(DisplayName = "Equivalence surcharge: Manual IVA 2026 p.290 (9), 24,000 gives IVA 5,040 and RE 1,248")]
    public void EquivalenceSurcharge_ManualExample()
    {
        var parts = Parts("re", 24000m);

        Assert.Equal(2, parts.Count);
        Assert.Equal(("es-iva", Aeat, 5040.00m), parts.Single(p => p.PartId == "es-iva"));
        Assert.Equal(("es-re", Aeat, 1248.00m), parts.Single(p => p.PartId == "es-re"));
    }

    [Fact(DisplayName = "Equivalence surcharge: Manual IVA 2026 p.292 (14), 12,000 x 5.2% = 624")]
    public void EquivalenceSurcharge_SecondManualExample()
    {
        Assert.Equal(624.00m, Parts("re", 12000m).Single(p => p.PartId == "es-re").Amount);
    }

    [Theory(DisplayName = "Equivalence surcharge by hand from LIVA art. 161: 1,000.00 at 10% + 1.4%; 250.00 at 4% + 0.5%")]
    [InlineData("re-reduced", "1000.00", "100.00", "14.00")]
    [InlineData("re-super-reduced", "250.00", "10.00", "1.25")]
    public void EquivalenceSurcharge_ByHand(string codeId, string amount, string iva, string surcharge)
    {
        var parts = Parts(codeId, decimal.Parse(amount, CultureInfo.InvariantCulture));

        Assert.Equal(2, parts.Count);
        Assert.Equal(decimal.Parse(iva, CultureInfo.InvariantCulture), parts[0].Amount);
        Assert.Equal(decimal.Parse(surcharge, CultureInfo.InvariantCulture), parts[1].Amount);
    }

    [Fact(DisplayName = "Equivalence surcharge on tobacco: LIVA art. 161.4º, 1.75%")]
    public void EquivalenceSurcharge_Tobacco()
    {
        Assert.Equal(22.75m, Percent("re-tobacco", SaleDate));
    }

    [Theory(DisplayName = "A retailer under the equivalence surcharge claims nothing back (LIVA art. 154.Dos)")]
    [InlineData("re")]
    [InlineData("re-reduced")]
    [InlineData("re-super-reduced")]
    [InlineData("re-basic-food")]
    [InlineData("re-oils-pasta")]
    [InlineData("re-tobacco")]
    public void EquivalenceSurcharge_NotClaimable(string codeId)
    {
        Assert.All(Rules.Code(codeId)!.Parts, p => Assert.Equal(0m, Share(codeId, p.PartId)));
    }

    [Fact(DisplayName = "Farm compensation: Manual IVA 2026 p.291, 15,000 plus 12% = 16,800")]
    public void FarmCompensation_ManualExample()
    {
        var part = Assert.Single(Parts("reagp-agriculture", 15000m));

        Assert.Equal(1800.00m, part.Amount);
        Assert.Equal(16800.00m, 15000m + part.Amount);
        Assert.True(Rules.Code("reagp-agriculture")!.ForSales);
    }

    [Theory(DisplayName = "Farm compensation by hand from LIVA art. 130.Cinco: 2,000.00 x 10.5%; 333.33 x 12%")]
    [InlineData("reagp-livestock", "2000.00", "210.00")]
    [InlineData("reagp-agriculture", "333.33", "40.00")]
    public void FarmCompensation_ByHand(string codeId, string amount, string expected)
    {
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture),
            Assert.Single(Parts(codeId, decimal.Parse(amount, CultureInfo.InvariantCulture))).Amount);
    }

    [Fact(DisplayName = "Cash accounting is offered: LIVA art. 163 decies, turnover up to EUR 2,000,000")]
    public void CashAccounting()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods, m => m.IsDefault);

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    [Fact(DisplayName = "Frequencies: quarterly by default (RIVA art. 71.3), monthly, and yearly from 2027 (LIVA art. 163 duotricies)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency(Aeat)!;

        Assert.Null(agency.Region);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal(
            new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly }.Order(),
            agency.Frequencies.Order());
    }

    [Theory(DisplayName = "Due dates: RIVA art. 71.4 and Manual IVA 2026 Plazos de presentación, a Sunday moving to Monday (Ley 39/2015 art. 30.5)")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-20")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-06-30", "2027-07-20")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-09-30", "2027-10-20")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-12-31", "2028-01-31")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-03-01")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-02-28", "2027-03-30")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-05-31", "2027-06-30")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-12-31", "2028-01-31")]
    [InlineData(SalesTaxFrequency.Yearly, "2027-12-31", "2028-01-31")]
    public void DueDates(SalesTaxFrequency frequency, string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), Due(frequency, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture)));
    }

    [Fact(DisplayName = "Basic food: RDL 4/2024 art. 1.Dos 2% to 2024-12-31, art. 2 and LIVA art. 91.Dos 4% from 2025-01-01")]
    public void BasicFood_RateChange()
    {
        Assert.Equal(2m, Percent("basic-food", new DateTime(2024, 12, 31)));
        Assert.Equal(4m, Percent("basic-food", new DateTime(2025, 1, 1)));
        Assert.Equal(0m, Percent("basic-food", new DateTime(2024, 9, 30)));
        Assert.Equal(2m, Percent("basic-food", new DateTime(2024, 10, 1)));
        // By hand: 50.00 of bread on 2024-12-31 at 2% = 1.00, on 2025-01-01 at 4% = 2.00.
        Assert.Equal(1.00m, Assert.Single(Parts("basic-food", 50.00m, new DateTime(2024, 12, 31))).Amount);
        Assert.Equal(2.00m, Assert.Single(Parts("basic-food", 50.00m, new DateTime(2025, 1, 1))).Amount);
    }

    [Fact(DisplayName = "Seed oil: Manual IVA 2026 p.260, 1,000 at 5% = 50 on 2024-09-30, 2,500 at 7.5% = 187.5 from 2024-10-01")]
    public void OilsAndPasta_RateChange()
    {
        Assert.Equal(50.00m, Assert.Single(Parts("oils-pasta", 1000m, new DateTime(2024, 9, 30))).Amount);
        Assert.Equal(187.50m, Assert.Single(Parts("oils-pasta", 2500m, new DateTime(2024, 10, 1))).Amount);
        Assert.Equal(7.5m, Percent("oils-pasta", new DateTime(2024, 12, 31)));
        Assert.Equal(10m, Percent("oils-pasta", new DateTime(2025, 1, 1)));
    }

    [Fact(DisplayName = "Equivalence surcharge on basic food: RDL 4/2024 art. 1, 0.26% to 2024-12-31, LIVA art. 161 0.5% from 2025-01-01")]
    public void EquivalenceSurcharge_BasicFood_RateChange()
    {
        Assert.Equal(2.26m, Percent("re-basic-food", new DateTime(2024, 12, 31)));
        Assert.Equal(4.5m, Percent("re-basic-food", new DateTime(2025, 1, 1)));
        Assert.Equal(8.5m, Percent("re-oils-pasta", new DateTime(2024, 12, 31)));
        Assert.Equal(11.4m, Percent("re-oils-pasta", new DateTime(2025, 1, 1)));
    }

    [Fact(DisplayName = "Fuel: RDL 7/2026 art. 42, 10% from 2026-03-22; 21% again from 2026-07-01 (Manual IVA 2026 cap. 1)")]
    public void Fuel_RateChange()
    {
        Assert.Equal(21m, Percent("fuel", new DateTime(2026, 3, 21)));
        Assert.Equal(10m, Percent("fuel", new DateTime(2026, 3, 22)));
        Assert.Equal(10m, Percent("fuel", new DateTime(2026, 6, 30)));
        Assert.Equal(21m, Percent("fuel", new DateTime(2026, 7, 1)));
    }

    private static (CompanyData Data, TaxRegistration Reg, SalesTaxRulesService Service) SchemeCompany(string methodId)
    {
        SalesTaxRulesService service = SalesTaxTestRules.Service("ES");
        TaxRegistration reg = SalesTaxSchemesTests.Registration("ES", Aeat, methodId, string.Empty);
        return (SalesTaxSchemesTests.Company("Spain", "Madrid", "EUR", reg), reg, service);
    }

    [Theory(DisplayName = "Equivalence surcharge and REAGP methods owe nothing on sales and claim nothing (LIVA art. 154.Dos, art. 129.Uno, art. 130.Uno)")]
    [InlineData("equivalence-surcharge")]
    [InlineData("farm-flat-rate")]
    public void NoReturnMethods(string methodId)
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods, m => m.Id == methodId);
        SchemeRateRule rate = Assert.Single(method.Rates);

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.Tax, method.Base);
        Assert.Equal(0m, rate.Percent);
        // LIVA disposición final tercera: the law and both regimes apply from 1 January 1993.
        Assert.Equal(new DateTime(1993, 1, 1), rate.From);
        Assert.False(method.IsDefault);
        Assert.False(method.ClaimsCapitalPurchases);
        Assert.Contains(methodId, Rules.Agency(Aeat)!.FilingMethods);
    }

    [Fact(DisplayName = "Equivalence surcharge retailer: Manual IVA 2026 p.171 and p.290 (9), buys 24,000 + IVA 5,040 + RE 1,248, claims nothing and owes nothing")]
    public void EquivalenceSurchargeRetailer_ManualExample()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("equivalence-surcharge");
        Expense stock = SalesTaxSchemesTests.Purchase(data, service, "ES:re", 24000.00m, new DateTime(2027, 2, 1), "EUR");

        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, service);
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(6288.00m, stock.TaxAmount);
        Assert.Equal(0m, PurchaseTax.Claimable(stock, rule));
        Assert.Equal(30288.00m, PurchaseTax.Cost(stock, rule));
        Assert.Equal(0m, amounts.Parts.Sum(p => p.ClaimedBack));
        Assert.Equal(0m, amounts.Owed);
    }

    [Fact(DisplayName = "Equivalence surcharge retailer by hand from LIVA art. 154.Dos and Tres: sells 1,000.00 + 21% = 210.00 IVA, keeps it and owes 0")]
    public void EquivalenceSurchargeRetailer_StandardSale_ByHand()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("equivalence-surcharge");
        SalesTaxSchemesTests.Sale(data, service, "ES:standard", 1000.00m, SaleDate, "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(210.00m, amounts.Parts.Single(p => p.PartId == "es-iva").Collected);
        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(210.00m, amounts.Kept);
        Assert.Equal(0m, Assert.Single(SalesTaxSchemes.PerSale(data, reg, service)).OwedUSD);
    }

    [Fact(DisplayName = "Equivalence surcharge retailer by hand from LIVA art. 154.Dos: 500.00 food at 10% + 200.00 books at 4% = 58.00 kept; 300.00 bought at 10% + 1.4% claims nothing")]
    public void EquivalenceSurchargeRetailer_ReducedSales_ByHand()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("equivalence-surcharge");
        SalesTaxSchemesTests.Sale(data, service, "ES:food", 500.00m, SaleDate, "EUR");
        SalesTaxSchemesTests.Sale(data, service, "ES:books", 200.00m, SaleDate, "EUR");
        Expense stock = SalesTaxSchemesTests.Purchase(data, service, "ES:re-reduced", 300.00m, new DateTime(2027, 1, 20), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        // 300.00 x 10% = 30.00 IVA and 300.00 x 1.4% = 4.20 RE, all of it a cost.
        Assert.Equal(34.20m, PurchaseTax.Cost(stock, PurchaseTax.RuleFor(data, service)) - 300.00m);
        Assert.Equal(0m, amounts.Parts.Sum(p => p.ClaimedBack));
        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(58.00m, amounts.Kept);
    }

    [Fact(DisplayName = "Equivalence surcharge retailer by hand from LIVA art. 154.Uno: a reverse-charge purchase of 3,000.00 still owes 630.00, with nothing to claim")]
    public void EquivalenceSurchargeRetailer_ReverseCharge_ByHand()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("equivalence-surcharge");
        SalesTaxSchemesTests.Purchase(data, service, "ES:reverse-charge", 3000.00m, new DateTime(2027, 2, 1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(630.00m, amounts.Parts.Single(p => p.PartId == "es-iva").ReverseCharge);
        Assert.Equal(630.00m, amounts.Owed);
    }

    [Fact(DisplayName = "REAGP farmer: Manual IVA 2026 p.291, sells 15,000 plus 12% = 16,800, keeps the 1,800 and owes nothing")]
    public void FarmFlatRate_ManualExample()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("farm-flat-rate");
        Revenue sale = SalesTaxSchemesTests.Sale(data, service, "ES:reagp-agriculture", 15000.00m, SaleDate, "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(16800.00m, sale.Total);
        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(1800.00m, amounts.Kept);
    }

    [Fact(DisplayName = "REAGP farmer by hand from LIVA art. 130.Uno and Cinco: 2,000.00 of livestock x 10.5% = 210.00 kept; 1,000.00 bought at 21% claims nothing")]
    public void FarmFlatRate_Livestock_ByHand()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("farm-flat-rate");
        SalesTaxSchemesTests.Sale(data, service, "ES:reagp-livestock", 2000.00m, SaleDate, "EUR");
        Expense feed = SalesTaxSchemesTests.Purchase(data, service, "ES:standard", 1000.00m, new DateTime(2027, 1, 20), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(0m, PurchaseTax.Claimable(feed, PurchaseTax.RuleFor(data, service)));
        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(210.00m, amounts.Kept);
    }

    [Fact(DisplayName = "REAGP farmer by hand from LIVA art. 130.Cinco.1º: 333.33 of produce x 12% = 40.00 kept, nothing owed")]
    public void FarmFlatRate_Produce_ByHand()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = SchemeCompany("farm-flat-rate");
        SalesTaxSchemesTests.Sale(data, service, "ES:reagp-agriculture", 333.33m, SaleDate, "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(40.00m, amounts.Kept);
    }

    [Theory(DisplayName = "Energy at 10% from 2026-03-22 to 2026-05-31, 21% from 2026-06-01: RDL 7/2026 art. 42, Tipos IVA 2026 note (1), Manual IVA 2026 cap. 1")]
    [InlineData("electricity")]
    [InlineData("electricity-vulnerable")]
    [InlineData("gas-biomass")]
    public void Energy_RateChange(string codeId)
    {
        Assert.Equal(21m, Percent(codeId, new DateTime(2026, 3, 21)));
        Assert.Equal(10m, Percent(codeId, new DateTime(2026, 3, 22)));
        Assert.Equal(10m, Percent(codeId, new DateTime(2026, 5, 31)));
        Assert.Equal(21m, Percent(codeId, new DateTime(2026, 6, 1)));
        Assert.Equal(21m, Percent(codeId, SaleDate));
    }

    [Fact(DisplayName = "Electricity for severely vulnerable customers: 10% to 2024-12-31 (Tipos IVA 2024 note (2)), 21% from 2025-01-01 (Tipos IVA 2025 12º)")]
    public void ElectricityVulnerable_2025RateChange()
    {
        Assert.Equal(10m, Percent("electricity-vulnerable", new DateTime(2024, 12, 31)));
        Assert.Equal(21m, Percent("electricity-vulnerable", new DateTime(2025, 1, 1)));
        Assert.Equal(21m, Percent("electricity", new DateTime(2025, 1, 1)));
        // By hand: a 100.00 bill on 2026-04-15 at 10% = 10.00.
        Assert.Equal(10.00m, Assert.Single(Parts("electricity", 100.00m, new DateTime(2026, 4, 15))).Amount);
    }

    [Fact(DisplayName = "Butane, kerosene and fuels sold: 10% to 2026-06-30, 21% from 2026-07-01 (Manual IVA 2026 cap. 1, Tipos IVA 2026 note (2))")]
    public void FuelsSale_RateChange()
    {
        Assert.Equal(10m, Percent("fuels", new DateTime(2026, 6, 30)));
        Assert.Equal(21m, Percent("fuels", new DateTime(2026, 7, 1)));
        Assert.True(Rules.Code("fuels")!.ForSales);
    }

    [Fact(DisplayName = "Fermented milk: 10% to 2024-12-21, 4% from 2024-12-22 (Ley 7/2024 final provision 1.Dos, Tipos IVA 2024 note (9))")]
    public void FermentedMilk_RateChange()
    {
        Assert.Equal(10m, Percent("fermented-milk", new DateTime(2024, 12, 21)));
        Assert.Equal(4m, Percent("fermented-milk", new DateTime(2024, 12, 22)));
        // By hand: 50.00 of yoghurt at 10% = 5.00, then at 4% = 2.00.
        Assert.Equal(5.00m, Assert.Single(Parts("fermented-milk", 50.00m, new DateTime(2024, 12, 21))).Amount);
        Assert.Equal(2.00m, Assert.Single(Parts("fermented-milk", 50.00m, new DateTime(2024, 12, 22))).Amount);
    }

    [Fact(DisplayName = "Short furnished lets: exempt to 2026-11-30, 10% from 2026-12-01 (RDL 29/2026 art. 7.Uno and Dos, Tipos IVA 2026 note (4))")]
    public void ShortLet_RateChange()
    {
        Assert.Null(Rules.Part("es-iva-short-let")!.PercentOn(new DateTime(2026, 11, 30)));
        Assert.Equal(10m, Percent("short-let", new DateTime(2026, 12, 1)));
        // By hand: 400.00 for four nights at 10% = 40.00.
        Assert.Equal(40.00m, Assert.Single(Parts("short-let", 400.00m, new DateTime(2026, 12, 1))).Amount);
    }

    [Fact(DisplayName = "Renovation of homes let as a main residence: 21% to 2026-11-30, 10% from 2026-12-01 (RDL 29/2026 art. 7.Tres, Tipos IVA 2026 note (6))")]
    public void RentalRenovation_RateChange()
    {
        // By hand: 2,000.00 of work at 21% = 420.00, then at 10% = 200.00.
        Assert.Equal(420.00m, Assert.Single(Parts("rental-renovation", 2000.00m, new DateTime(2026, 11, 30))).Amount);
        Assert.Equal(200.00m, Assert.Single(Parts("rental-renovation", 2000.00m, new DateTime(2026, 12, 1))).Amount);
    }

    [Fact(DisplayName = "Protected housing with permanent status sold by the developer: 10% to 2026-11-30, 4% from 2026-12-01 (RDL 29/2026 art. 7.Cuatro, Tipos IVA 2026 1.6º and 1.7º)")]
    public void ProtectedHousing_RateChange()
    {
        Assert.Equal(10m, Percent("protected-housing", new DateTime(2026, 11, 30)));
        Assert.Equal(4m, Percent("protected-housing", new DateTime(2026, 12, 1)));
    }

    [Fact(DisplayName = "Rates in force before RDL 20/2012 are not in the file")]
    public void StandardRate_StartsOnSeptember1_2012()
    {
        Assert.Null(Rules.Part("es-iva")!.PercentOn(new DateTime(2012, 8, 31)));
        Assert.Equal(21m, Rules.Part("es-iva")!.PercentOn(new DateTime(2012, 9, 1)));
    }

    [Fact(DisplayName = "Place of supply: home sale in another Spanish region owes Spanish IVA")]
    public void Place_HomeSale()
    {
        CompanyData data = SpanishCompany();
        string madrid = AddCustomer(data, "Spain", "Madrid");
        string catalonia = AddCustomer(data, "Spain", "Cataluña");
        TaxCodeChooser chooser = Chooser(data);

        TaxChoice home = chooser.ForSale(new SaleContext(SaleDate, madrid, null, false));
        TaxChoice region = chooser.ForSale(new SaleContext(SaleDate, catalonia, null, true));

        Assert.Equal("ES:standard", home.CodeId);
        Assert.Equal(Aeat, home.OwedToAgencyId);
        Assert.Equal("ES:standard", region.CodeId);
    }

    [Fact(DisplayName = "Place of supply: goods to a customer outside the EU are an exempt export (LIVA art. 21)")]
    public void Place_Export()
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "United States", "Texas");

        Assert.Equal("ES:export", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Theory(DisplayName = "Territories: goods from the Spanish IVA territory to Canarias, Ceuta or Melilla are exports (LIVA art. 3.Dos.1)")]
    [InlineData("Canarias")]
    [InlineData("Las Palmas")]
    [InlineData("Santa Cruz de Tenerife")]
    [InlineData("Ceuta")]
    [InlineData("Melilla")]
    public void Place_MadridToOtherTerritory(string region)
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "Spain", region);

        Assert.Equal("ES:export", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Fact(DisplayName = "Territories: goods from Canarias to Madrid are exports (LIVA art. 3.Dos.1)")]
    public void Place_CanariasToMadrid()
    {
        CompanyData data = SpanishCompany();
        data.Settings.Company.ProvinceState = "Canarias";
        string customer = AddCustomer(data, "Spain", "Madrid");

        Assert.Equal("ES:export", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Fact(DisplayName = "Territories: goods from Madrid to Sevilla stay in the Spanish IVA territory (LIVA art. 3.Uno)")]
    public void Place_MadridToSevilla()
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "Spain", "Sevilla");

        Assert.Equal("ES:standard", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Fact(DisplayName = "Territories: services to Canarias are not made exports (LIVA art. 69, only goods cross a territory)")]
    public void Place_ServiceToCanarias()
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "Spain", "Canarias");

        Assert.NotEqual("ES:export", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Place of supply: services to a business abroad are taxed where it is (LIVA art. 69.Uno.1º)")]
    public void Place_BusinessAbroad()
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "France", "Paris", "FR12345678901");

        Assert.Equal("ES:reverse-charge-sale", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Place of supply: services to a consumer abroad are taxed where the supplier is (LIVA art. 69.Uno.2º)")]
    public void Place_ConsumerAbroad()
    {
        CompanyData data = SpanishCompany();
        string customer = AddCustomer(data, "United States", "Texas");

        Assert.Equal("ES:standard", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true)).CodeId);
    }

    [Fact(DisplayName = "Place of supply: services bought from abroad are self-assessed (LIVA art. 84.Uno.2º a)")]
    public void Place_ImportedServices()
    {
        CompanyData data = SpanishCompany();
        string supplier = AddSupplier(data, "United States", "California");

        Assert.Equal("ES:reverse-charge", Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, true)).CodeId);
    }

    [Fact(DisplayName = "A car bought in Spain gets the 50% code")]
    public void Place_VehiclePurchase()
    {
        CompanyData data = SpanishCompany();
        string supplier = AddSupplier(data, "Spain", "Madrid");
        data.Categories.Add(new Category { Id = "cat-1", Name = "Company car", Type = CategoryType.Expense, PurchaseKind = "vehicles" });

        Assert.Equal("ES:vehicles", Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, "cat-1", false)).CodeId);
    }

    [Fact(DisplayName = "Rules for sellers based abroad: LIVA arts. 68, 69, 70 and 84")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
    }

    [Fact(DisplayName = "No registration threshold: LIVA art. 164.Uno.1º")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(0m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(Aeat, threshold.AgencyId);
        Assert.Null(threshold.Region);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    private const string Atc = "es-atc";

    private static CompanyData CanaryCompany(string province = "Las Palmas", string methodId = "regular")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Spain";
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = Guid.NewGuid().ToString("N"), Country = "ES", AgencyId = Atc, FilingMethodId = methodId, IsHome = true
        });
        return data;
    }

    [Theory(DisplayName = "IGIC rates: TR IGIC arts. 32 to 37, 0 / 1 / 3 / 5 / 7 / 9.5 / 15 / 20")]
    [InlineData("igic-zero", 0)]
    [InlineData("igic-specific", 1)]
    [InlineData("igic-super-reduced", 3)]
    [InlineData("igic-reduced", 5)]
    [InlineData("igic-standard", 7)]
    [InlineData("igic-increased-low", 9.5)]
    [InlineData("igic-increased", 15)]
    [InlineData("igic-special", 20)]
    public void IgicRates(string codeId, decimal percent)
    {
        Assert.Equal(percent, Percent(codeId, SaleDate));
        Assert.Equal("Canarias", Rules.Code(codeId)!.Region);
        Assert.All(Rules.Code(codeId)!.Parts, p => Assert.Equal(Atc, Rules.Part(p.PartId)!.AgencyId));
    }

    [Fact(DisplayName = "IGIC by hand: TR IGIC art. 32, 249.99 x 7% = 17.4993, rounds to 17.50")]
    public void IgicStandard_ByHand()
    {
        Assert.Equal(17.50m, Parts("igic-standard", 249.99m).Single().Amount);
    }

    [Fact(DisplayName = "IGIC 1% and 5% start on 2026-01-01 (Ley 9/2025 of Canarias)")]
    public void IgicNewRates_From2026()
    {
        Assert.Null(Rules.Part("es-igic-specific")!.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(1m, Rules.Part("es-igic-specific")!.PercentOn(new DateTime(2026, 1, 1)));
        Assert.Equal(5m, Rules.Part("es-igic-reduced")!.PercentOn(new DateTime(2026, 1, 1)));
    }

    [Theory(DisplayName = "Canary sale in the islands takes IGIC, not IVA (LIVA art. 3.Dos.1, TR IGIC art. 32)")]
    [InlineData("Las Palmas")]
    [InlineData("Santa Cruz de Tenerife")]
    [InlineData("Canarias")]
    public void Canary_LocalSale_TakesIgic(string province)
    {
        CompanyData data = CanaryCompany(province);
        string customer = AddCustomer(data, "Spain", "Santa Cruz de Tenerife");
        TaxCodeChooser chooser = Chooser(data);

        TaxChoice goods = chooser.ForSale(new SaleContext(SaleDate, customer, null, false));
        TaxChoice service = chooser.ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("ES:igic-standard", goods.CodeId);
        Assert.Equal(Atc, goods.OwedToAgencyId);
        Assert.False(goods.Unregistered);
        Assert.Equal("ES:igic-standard", service.CodeId);
    }

    [Theory(DisplayName = "Canary product kinds: TR IGIC art. 33 (medicines, books 0%) and art. 34 (food, clothing 3%)")]
    [InlineData("groceries", "ES:igic-food", 3)]
    [InlineData("medicine", "ES:igic-medicine", 0)]
    [InlineData("books", "ES:igic-books", 0)]
    [InlineData("childrensClothing", "ES:igic-clothing", 3)]
    [InlineData("restaurantMeals", "ES:igic-standard", 7)]
    public void Canary_ProductKinds(string kind, string codeId, decimal percent)
    {
        CompanyData data = CanaryCompany();
        data.Products.Add(new Product { Id = "prd-1", Name = "Item", TaxKind = kind });
        string customer = AddCustomer(data, "Spain", "Las Palmas");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(percent, Percent(codeId[3..], SaleDate));
    }

    [Fact(DisplayName = "Canary purchase from an island supplier takes IGIC; from the mainland it is outside both taxes")]
    public void Canary_Purchases()
    {
        CompanyData data = CanaryCompany();
        string local = AddSupplier(data, "Spain", "Las Palmas");
        string mainland = AddSupplier(data, "Spain", "Madrid");
        TaxCodeChooser chooser = Chooser(data);

        Assert.Equal("ES:igic-standard", chooser.ForPurchase(new PurchaseContext(SaleDate, local, null, null, false)).CodeId);
        Assert.Equal("ES:none", chooser.ForPurchase(new PurchaseContext(SaleDate, mainland, null, null, false)).CodeId);
    }

    [Fact(DisplayName = "Canary business buying services from abroad is not charged Spanish IVA reverse charge (LIVA art. 3.Dos.1)")]
    public void Canary_ImportedServices_NoIva()
    {
        CompanyData data = CanaryCompany();
        string supplier = AddSupplier(data, "United States", "California");

        Assert.NotEqual("ES:reverse-charge", Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, true)).CodeId);
    }

    [Fact(DisplayName = "A new Canary company is suggested the Agencia Tributaria Canaria, quarterly")]
    public void Canary_Suggestion()
    {
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Spain", "Santa Cruz de Tenerife", SalesTaxTestRules.Service("ES")));

        Assert.Equal(Atc, reg.AgencyId);
        Assert.Equal(SalesTaxFrequency.Quarterly, reg.Frequency);
    }

    [Theory(DisplayName = "Modelo 420 due dates: 20 April, July and October, 31 January, a weekend moving to Monday (ATC)")]
    [InlineData("2027-03-31", "2027-04-20")]
    [InlineData("2027-06-30", "2027-07-20")]
    [InlineData("2027-09-30", "2027-10-20")]
    [InlineData("2026-12-31", "2027-02-01")]
    [InlineData("2027-12-31", "2028-01-31")]
    public void Canary_DueDates(string periodEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, Atc, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture), SalesTaxFrequency.Quarterly));
    }

    [Fact(DisplayName = "REPEP: TR IGIC art. 89, EUR 30,000 up to 2026 and EUR 50,000 from 2027; sales owe no IGIC")]
    public void Canary_Repep()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Id == "repep");
        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Contains("30,000", method.Rates[0].Name);
        Assert.Contains("50,000", method.Rates[1].Name);
        Assert.Equal(new DateTime(2027, 1, 1), method.Rates[1].From);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("igic-small-business")!.Treatment);

        CompanyData data = CanaryCompany(methodId: "repep");
        string customer = AddCustomer(data, "Spain", "Las Palmas");
        Assert.Equal("ES:igic-small-business", Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false)).CodeId);
    }

    [Theory(DisplayName = "Ceuta and Melilla: no IVA (LIVA art. 3.Dos.1); IPSI is not modelled, so the owner sets the rates")]
    [InlineData("Ceuta")]
    [InlineData("Melilla")]
    public void CeutaMelilla_NoIva(string city)
    {
        SalesTaxRulesService service = SalesTaxTestRules.Service("ES");
        TaxRegistration reg = Assert.Single(RegistrationSuggestions.For("Spain", city, service));
        Assert.Equal(TaxCodeCatalog.CustomPrefix + "ES", reg.AgencyId);

        var data = new CompanyData();
        data.Settings.Company.Country = "Spain";
        data.Settings.Company.ProvinceState = city;
        data.Settings.Company.SalesTaxRegistrations.Add(reg);
        Assert.Equal(city, RegistrationSuggestions.UncheckedRegion(data.Settings.Company, service));

        string customer = AddCustomer(data, "Spain", city);
        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));
        Assert.NotEqual("ES:standard", choice.CodeId);
    }

    [Fact(DisplayName = "Annual regime: three payments on account are taken off the annual return (RIVA art. 61 octodecies.4)")]
    public void AnnualRegime_PaymentsOnAccount()
    {
        SalesTaxRulesService service = SalesTaxTestRules.Service("ES");
        TaxRegistration reg = SalesTaxSchemesTests.Registration("ES", Aeat, "regular", string.Empty);
        reg.Frequency = SalesTaxFrequency.Yearly;
        reg.Advances = [new SalesTaxAdvance { Year = 2027, Amount = 900m }];
        CompanyData data = SalesTaxSchemesTests.Company("Spain", "Madrid", "EUR", reg);
        SalesTaxSchemesTests.Sale(data, service, "ES:standard", 10000m, new DateTime(2027, 5, 10), "EUR");

        var year = new SalesTaxPeriods.Period(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31), new DateTime(2028, 1, 31));
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, year, rules: service);

        // 10,000 x 21% = 2,100, less 3 x 300 paid on account = 1,200.
        Assert.Equal(900m, amounts.Advance);
        Assert.Equal(1200m, amounts.Owed);
    }
}
