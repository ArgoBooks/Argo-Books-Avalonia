using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class CoRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CO");

    private static decimal Tax(string codeId, decimal amountBeforeTax, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"CO has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amountBeforeTax * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static decimal Share(string codeId)
    {
        CodePartRule part = Assert.Single(Rules.Code(codeId)!.Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Colombia";
        data.Settings.Company.ProvinceState = "Bogotá D.C.";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-iva", Country = "CO", AgencyId = "co-dian", Frequency = SalesTaxFrequency.FourMonthly, IsHome = true
        });
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-inc", Country = "CO", AgencyId = "co-dian-inc", Frequency = SalesTaxFrequency.TwoMonthly, IsHome = true
        });
        return data;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CO");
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

    [Fact(DisplayName = "ET art. 468: a COP 1,000,000.00 sale takes IVA at the 19% general rate, COP 190,000.00, owed to the DIAN")]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("co-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal("co-dian", Rules.Part("co-iva")!.AgencyId);
        Assert.Equal(190000.00m, Tax("standard", 1000000.00m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 468, by hand: 19% of COP 1,234,567.89 is 234,567.8991, rounded to COP 234,567.90")]
    public void StandardSale_Rounds()
    {
        Assert.Equal(234567.90m, Tax("standard", 1234567.89m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 468, by hand: a tax-included price of COP 119,000.00 holds COP 19,000.00 of IVA")]
    public void TaxIncludedPrice()
    {
        decimal rate = Rules.Part("co-iva")!.PercentOn(SaleDate)!.Value;
        decimal beforeTax = Math.Round(119000.00m / (1 + rate / 100m), 2, MidpointRounding.AwayFromZero);

        Assert.Equal(100000.00m, beforeTax);
        Assert.Equal(19000.00m, 119000.00m - beforeTax);
    }

    [Fact(DisplayName = "Ley 1819 de 2016 art. 184 (ET art. 468): 19% applies from the 2017 tax year")]
    public void GeneralRate_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("co-iva")!;

        Assert.Null(part.PercentOn(new DateTime(2016, 12, 31)));
        Assert.Equal(19m, part.PercentOn(new DateTime(2017, 1, 1)));
        Assert.Equal(19m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "ET arts. 468-1 and 468-3: goods and services at 5%, COP 50,000.00 on COP 1,000,000.00")]
    public void ReducedRate()
    {
        TaxCodeRule code = Rules.Code("reduced")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.False(code.IsDefault);
        Assert.Equal("co-iva-5", Assert.Single(code.Parts).PartId);
        Assert.Equal("co-dian", Rules.Part("co-iva-5")!.AgencyId);
        Assert.Equal(50000.00m, Tax("reduced", 1000000.00m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 468-3: the 5% services apply \"a partir del 1o de enero de 2013\"")]
    public void ReducedRate_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("co-iva-5")!;

        Assert.Null(part.PercentOn(new DateTime(2012, 12, 31)));
        Assert.Equal(5m, part.PercentOn(new DateTime(2013, 1, 1)));
    }

    [Theory(DisplayName = "ET arts. 477, 478 and 481: exempt goods, books, newspapers and exports carry no IVA but keep the right to claim (zero-rated)")]
    [InlineData("exempt", null)]
    [InlineData("books", "books")]
    [InlineData("newspapers", "newspapers")]
    [InlineData("export", null)]
    public void ExemptWithRefundCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Theory(DisplayName = "ET arts. 424 and 476 num. 1, 5 and 15: medicines, health services, education and residential rent are excluded from IVA")]
    [InlineData("excluded", null)]
    [InlineData("medicine", "medicine")]
    [InlineData("healthcare", "healthcare")]
    [InlineData("education", "education")]
    [InlineData("residential-rent", "residentialRent")]
    public void ExcludedCodes(string codeId, string? productKind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(productKind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "ET art. 481 a and c: exports of goods and of services used abroad are exempt and only a sale code")]
    public void ExportCode()
    {
        TaxCodeRule code = Rules.Code("export")!;

        Assert.False(code.ForPurchases);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
    }

    [Fact(DisplayName = "ET arts. 512-1 num. 3 and 512-9: restaurant meals take the 8% national consumption tax, COP 20,000.00 on COP 250,000.00, on its own return")]
    public void RestaurantSale_ConsumptionTax()
    {
        TaxCodeRule code = Rules.Code("restaurant-inc")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("restaurantMeals", code.ProductKind);
        Assert.False(code.ForPurchases);
        Assert.Equal("co-inc", Assert.Single(code.Parts).PartId);
        Assert.Equal("co-dian-inc", Rules.Part("co-inc")!.AgencyId);
        Assert.Equal(20000.00m, Tax("restaurant-inc", 250000.00m, SaleDate));
    }

    [Fact(DisplayName = "Ley 2068 de 2020 art. 47: the restaurant consumption tax is 0% up to 31 December 2021 and 8% (ET art. 512-9) from 1 January 2022")]
    public void ConsumptionTax_RateChange_2022()
    {
        TaxPartRule part = Rules.Part("co-inc")!;

        Assert.Equal(0m, part.PercentOn(new DateTime(2021, 12, 31)));
        Assert.Equal(8m, part.PercentOn(new DateTime(2022, 1, 1)));
    }

    [Fact(DisplayName = "Decreto Legislativo 682 de 2020 arts. 9 and 12 (Diario Oficial 51.321, 21 May 2020): the restaurant consumption tax is 0% from the day the decree is published")]
    public void ConsumptionTax_RateChange_2020()
    {
        TaxPartRule part = Rules.Part("co-inc")!;

        Assert.Equal(8m, part.PercentOn(new DateTime(2020, 5, 20)));
        Assert.Equal(0m, part.PercentOn(new DateTime(2020, 5, 21)));
    }

    [Fact(DisplayName = "Ley 1607 de 2012 art. 71: the national consumption tax starts on 1 January 2013")]
    public void ConsumptionTax_StartsOnItsDate()
    {
        TaxPartRule part = Rules.Part("co-inc")!;

        Assert.Null(part.PercentOn(new DateTime(2012, 12, 31)));
        Assert.Equal(8m, part.PercentOn(new DateTime(2013, 1, 1)));
    }

    [Fact(DisplayName = "ET art. 512-1: the consumption tax \"no genera impuestos descontables\", so a COP 100,000.00 restaurant bill's COP 8,000.00 is a cost")]
    public void MealsPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Code("meals")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("meals", code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal("co-inc", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share("meals"));
        Assert.Equal(8000.00m, Tax("meals", 100000.00m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 491: IVA on fixed assets gives no claim, so COP 1,900,000.00 on a COP 10,000,000.00 machine is not claimable")]
    public void CapitalPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Code("capital")!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal("capital", code.PurchaseKind);
        Assert.False(code.ForSales);
        Assert.Equal("co-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(0m, Share("capital"));
        Assert.Equal(1900000.00m, Tax("capital", 10000000.00m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 485: IVA billed on ordinary purchases is claimed in full")]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Share("standard"));
        Assert.Equal(1m, Share("reduced"));
    }

    [Fact(DisplayName = "ET arts. 420 par. 3, 437-2 num. 3 and 437-1 par. 1; DIAN Oficio 1239 de 2020: a business withholds 100% of the IVA on services from abroad, COP 950,000.00 on COP 5,000,000.00, and claims it back")]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.ImportedServicesCode!)!;

        Assert.Equal("reverse-charge-purchase", code.Id);
        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("co-iva", Assert.Single(code.Parts).PartId);
        Assert.Equal(1m, Share(code.Id));
        Assert.Equal(950000.00m, Tax(code.Id, 5000000.00m, SaleDate));
    }

    [Fact(DisplayName = "ET art. 481 a and c: a Colombian seller's exports carry no reverse-charge wording on the invoice")]
    public void SaleSide_NoReverseChargeNote()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ForSales && c.Treatment == TaxTreatment.ReverseCharge);
        Assert.Null(Rules.Code("export")!.InvoiceNote);
    }

    [Theory(DisplayName = "ET arts. 420 c and 468: a sale in Colombia, at home or in another department, takes 19%")]
    [InlineData("Bogotá D.C.")]
    [InlineData("Antioquia")]
    public void Sale_InColombia_TakesIva(string department)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Colombia", department);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("CO:standard", choice.CodeId);
        Assert.Equal("CO", choice.Place.Country);
        Assert.Equal("co-dian", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact(DisplayName = "ET art. 512-1 num. 3: a restaurant meal sold in Colombia starts with the consumption tax code, owed on the consumption tax return")]
    public void Sale_RestaurantMeal_TakesConsumptionTax()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Colombia", "Bogotá D.C.");
        data.Products.Add(new Product { Id = "prd-1", Name = "Almuerzo", TaxKind = "restaurantMeals" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("CO:restaurant-inc", choice.CodeId);
        Assert.False(choice.Unregistered);
        Assert.Equal("co-dian-inc", Rules.Part(Assert.Single(Rules.Code("restaurant-inc")!.Parts).PartId)!.AgencyId);
    }

    [Fact(DisplayName = "ET art. 424 (heading 30.04): medicines sold in Colombia are excluded from IVA")]
    public void Sale_Medicine_Excluded()
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Colombia", "Bogotá D.C.");
        data.Products.Add(new Product { Id = "prd-1", Name = "Acetaminofén", TaxKind = "medicine" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("CO:medicine", choice.CodeId);
    }

    [Theory(DisplayName = "ET art. 481 a: goods exported to a business or a consumer abroad are exempt")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_GoodsAbroad_IsAnExport(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("CO:export", choice.CodeId);
        Assert.Equal("CO", choice.Place.Country);
    }

    [Theory(DisplayName = "ET art. 481 c: services used only abroad by a business or a person with no activity in Colombia are exempt")]
    [InlineData("ZZ-123")]
    [InlineData(null)]
    public void Sale_ServicesAbroad_IsAnExport(string? taxNumber)
    {
        CompanyData data = Company();
        string customer = AddCustomer(data, "Zedland", "", taxNumber);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("CO:export", choice.CodeId);
        Assert.Equal("CO", choice.Place.Country);
    }

    [Fact(DisplayName = "ET art. 437-2 num. 3: a service bought from abroad starts with the withheld IVA code")]
    public void Purchase_ServiceFromAbroad()
    {
        CompanyData data = Company();
        string supplier = AddSupplier(data, "Zedland");

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, true));

        Assert.Equal("CO:reverse-charge-purchase", choice.CodeId);
    }

    [Theory(DisplayName = "ET arts. 491 and 512-1: fixed assets and restaurant meals bought in Colombia start with their not-claimable codes")]
    [InlineData("capital", "Machinery", "CO:capital")]
    [InlineData("meals", "Meals", "CO:meals")]
    public void Purchase_KindCodes(string kind, string name, string expected)
    {
        CompanyData data = Company();
        string supplier = AddSupplier(data, "Colombia");
        data.Categories.Add(new Category { Id = "cat-1", Name = name, Type = CategoryType.Expense, PurchaseKind = kind });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, "cat-1", false));

        Assert.Equal(expected, choice.CodeId);
    }

    [Fact(DisplayName = "ET arts. 420 c, par. 3 and d and 437 par. 2: foreign service providers owe IVA to consumers, businesses withhold it, and imported goods pay it at customs")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Null(place.BusinessServicesAbroadCode);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "ET art. 437 par. 3 and Resolución DIAN 000238 de 2025: individuals register for IVA at 3,500 UVT, 3,500 x COP 52,374 = COP 183,309,000.00")]
    public void IvaThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.AgencyId == "co-dian");

        Assert.Equal(183309000m, threshold.Amount);
        Assert.Equal("COP", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("3,500 UVT", threshold.Text);
        Assert.Contains("NIT", threshold.Text);
    }

    [Fact(DisplayName = "ET art. 512-13 and Resolución DIAN 000238 de 2025: individual restaurants owe the consumption tax at 3,500 UVT, COP 183,309,000.00")]
    public void ConsumptionTaxThreshold()
    {
        ThresholdRule threshold = Rules.Thresholds.Single(t => t.AgencyId == "co-dian-inc");

        Assert.Equal(183309000m, threshold.Amount);
        Assert.Equal("COP", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("NIT", threshold.Text);
    }

    [Fact(DisplayName = "ET art. 600 and Decreto 2229 de 2023 arts. 1.6.1.13.2.30 to .32: IVA is bimonthly or four-monthly, the consumption tax bimonthly")]
    public void Agencies()
    {
        TaxAgencyRule iva = Rules.Agency("co-dian")!;
        TaxAgencyRule inc = Rules.Agency("co-dian-inc")!;

        Assert.Equal(2, Rules.Agencies.Count);
        Assert.Equal("COP", iva.Currency);
        Assert.Equal([SalesTaxFrequency.TwoMonthly, SalesTaxFrequency.FourMonthly], iva.Frequencies);
        Assert.Equal(SalesTaxFrequency.FourMonthly, iva.DefaultFrequency);
        Assert.Equal(1, iva.DefaultYearStartMonth);
        Assert.Equal(["regular", "simple"], iva.FilingMethods);
        Assert.Equal([SalesTaxFrequency.TwoMonthly], inc.Frequencies);
        Assert.Equal(SalesTaxFrequency.TwoMonthly, inc.DefaultFrequency);
    }

    // The 7th business day of each due month, counting Monday to Friday less Ley 51 de 1983's holidays: 22 Mar (19 Mar moved), 10 May (Ascension), 5 Jul (29 Jun moved), 1 and 15 Nov, 10 Jan 2028 (6 Jan moved).
    [Theory(DisplayName = "Decreto 2229 de 2023 art. 1.6.1.13.2.30 and Ley 51 de 1983 art. 1: a bimonthly IVA return for NIT ending 1 is due on the 7th business day of the next month")]
    [InlineData(2027, 2, 28, 2027, 3, 9)]
    [InlineData(2027, 4, 30, 2027, 5, 12)]
    [InlineData(2027, 6, 30, 2027, 7, 12)]
    [InlineData(2027, 8, 31, 2027, 9, 9)]
    [InlineData(2027, 10, 31, 2027, 11, 10)]
    [InlineData(2027, 12, 31, 2028, 1, 12)]
    public void DueDates_Bimonthly_2027(int endYear, int endMonth, int endDay, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), Due("co-dian", SalesTaxFrequency.TwoMonthly, new DateTime(endYear, endMonth, endDay)));
    }

    [Theory(DisplayName = "Decreto 2229 de 2023 art. 1.6.1.13.2.31 and Ley 51 de 1983 art. 1: a four-monthly IVA return for NIT ending 1 is due on the 7th business day of the next month")]
    [InlineData(2027, 4, 30, 2027, 5, 12)]
    [InlineData(2027, 8, 31, 2027, 9, 9)]
    [InlineData(2027, 12, 31, 2028, 1, 12)]
    public void DueDates_FourMonthly_2027(int endYear, int endMonth, int endDay, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), Due("co-dian", SalesTaxFrequency.FourMonthly, new DateTime(endYear, endMonth, endDay)));
    }

    [Theory(DisplayName = "Decreto 2229 de 2023 art. 1.6.1.13.2.32: the consumption tax return falls on the bimonthly IVA days")]
    [InlineData(2027, 2, 28, 2027, 3, 9)]
    [InlineData(2027, 6, 30, 2027, 7, 12)]
    [InlineData(2027, 12, 31, 2028, 1, 12)]
    public void DueDates_ConsumptionTax_2027(int endYear, int endMonth, int endDay, int dueYear, int dueMonth, int dueDay)
    {
        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), Due("co-dian-inc", SalesTaxFrequency.TwoMonthly, new DateTime(endYear, endMonth, endDay)));
    }

    // The days are 2027's, so only the period still open at checking, November to December 2026, is held to DIAN's published day.
    [Theory(DisplayName = "DIAN Vencimientos enero 2027 and Calendario Tributario 2026: the November to December 2026 return shows a date no later than 13 January 2027, DIAN's day for NIT ending 1")]
    [InlineData(2026, 12, 31, SalesTaxFrequency.TwoMonthly, 2027, 1, 13)]
    [InlineData(2026, 12, 31, SalesTaxFrequency.FourMonthly, 2027, 1, 13)]
    public void DueDates_OpenPeriod_NeverLaterThanDian(int endYear, int endMonth, int endDay, SalesTaxFrequency frequency, int dianYear, int dianMonth, int dianDay)
    {
        DateTime due = Due("co-dian", frequency, new DateTime(endYear, endMonth, endDay))!.Value;
        var dian = new DateTime(dianYear, dianMonth, dianDay);

        Assert.Equal(dian.Year, due.Year);
        Assert.Equal(dian.Month, due.Month);
        Assert.True(due <= dian);
    }

    // Holidays as above, plus 7 June 2027 (Sagrado Corazón moved): the 7th business day is 12 May and 10 June.
    [Theory(DisplayName = "Decreto 2229 de 2023 arts. 1.6.1.13.2.51 and 52: under SIMPLE the IVA goes with the two-monthly advance, January to February in May, March to April in June, the rest the next month")]
    [InlineData(2027, 2, 28, 2027, 5, 12)]
    [InlineData(2027, 4, 30, 2027, 6, 10)]
    [InlineData(2027, 6, 30, 2027, 7, 12)]
    [InlineData(2027, 12, 31, 2028, 1, 12)]
    public void DueDates_Simple_2027(int endYear, int endMonth, int endDay, int dueYear, int dueMonth, int dueDay)
    {
        DateTime? due = SalesTaxDueDates.For(Rules, "co-dian", new DateTime(endYear, endMonth, endDay), SalesTaxFrequency.TwoMonthly, filingMethodId: "simple");

        Assert.Equal(new DateTime(dueYear, dueMonth, dueDay), due);
    }

    [Fact(DisplayName = "ET art. 429: IVA arises on the invoice or delivery, so there is no cash basis; SIMPLE taxpayers pay IVA with their advances")]
    public void FilingMethods()
    {
        Assert.Equal(["regular", "simple"], Rules.FilingMethods.Select(m => m.Id));
        Assert.All(Rules.FilingMethods, m => Assert.Equal(FilingMethodKind.Regular, m.Kind));
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.IsDefault);

        Assert.Equal("regular", method.Id);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.IsDefault);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Ley 1480 de 2011 art. 26: prices shown to consumers include all taxes")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("COP", Rules.Currency);
    }

    [Fact(DisplayName = "The file is checked on 2026-12-25 and reviewed by 2027-12-21, before its 2027 due days run out")]
    public void ReviewDates()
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
