using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class InRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("IN");

    private static decimal Percent(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"IN has no code {id}.");

    /// <summary>Each part's tax on the amount, rounded per part, in the code's part order.</summary>
    private static decimal[] PartTaxes(string codeId, decimal amount, DateTime date) =>
        Code(codeId).Parts.Select(p => Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m)).ToArray();

    private static string[] PartNames(string codeId) => Code(codeId).Parts.Select(p => Rules.Part(p.PartId)!.Name).ToArray();

    private static FilingMethodRule Composition => Rules.FilingMethods.Single(m => m.Id == "composition");

    private static SchemeRateRule CompositionRow(string option, DateTime date) =>
        Composition.Rates.Where(r => r.Option == option && r.From <= date).MaxBy(r => r.From)!;

    [Fact(DisplayName = "Notification 1/2017 and 9/2025-Central Tax (Rate) Schedule II, UTGST 9/2025: a sale of 1,000.00 within the State owes CGST 90.00 and SGST 90.00")]
    public void StandardSale_WithinTheState()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.IsDefault && c.ForSales && c.Within == TaxCodeRule.HomeRegion);

        Assert.Equal("cgst-sgst-18", code.Id);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(new[] { 90.00m, 90.00m }, PartTaxes(code.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { "CGST", "SGST/UTGST" }, PartNames(code.Id));
        Assert.All(code.Parts, p => Assert.Equal("in-gst", Rules.Part(p.PartId)!.AgencyId));
        Assert.Equal("INR", Rules.Currency);
    }

    [Fact(DisplayName = "Notification 1/2017 and 9/2025-Integrated Tax (Rate) Schedule II, IGST Act s.7: a sale of 1,000.00 to another State owes IGST 180.00")]
    public void StandardSale_ToAnotherState()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.IsDefault && c.ForSales && c.Within == TaxCodeRule.OtherRegion);

        Assert.Equal("igst-18", code.Id);
        Assert.Equal(new[] { 180.00m }, PartTaxes(code.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { "IGST" }, PartNames(code.Id));
        Assert.Equal("in-gst", Rules.Part(code.Parts[0].PartId)!.AgencyId);
    }

    [Fact(DisplayName = "One GST portal for CGST, SGST and IGST; no code or agency is tied to one State")]
    public void OneAgency_NoRegionalCodes()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("in-gst", agency.Id);
        Assert.Null(agency.Region);
        Assert.All(Rules.Codes, c => Assert.Null(c.Region));
        Assert.All(Rules.Parts, p => Assert.Null(p.AgencyForHomeRegion));
    }

    [Theory(DisplayName = "Notification 9/2025-CT(R), UT(R) and IT(R) rates para (i) to (vi): each rate as CGST + SGST within the State and IGST between States, on 1,000.00")]
    [InlineData("cgst-sgst-5", "igst-5", "25.00", "50.00")]
    [InlineData("cgst-sgst-18", "igst-18", "90.00", "180.00")]
    [InlineData("cgst-sgst-40", "igst-40", "200.00", "400.00")]
    [InlineData("cgst-sgst-3", "igst-3", "15.00", "30.00")]
    [InlineData("cgst-sgst-0.25", "igst-0.25", "1.25", "2.50")]
    [InlineData("cgst-sgst-1.5", "igst-1.5", "7.50", "15.00")]
    public void RatePairs(string within, string between, string eachHalf, string igst)
    {
        Assert.Equal(TaxCodeRule.HomeRegion, Code(within).Within);
        Assert.Equal(TaxCodeRule.OtherRegion, Code(between).Within);
        Assert.Equal(new[] { Percent(eachHalf), Percent(eachHalf) }, PartTaxes(within, 1000.00m, SaleDate));
        Assert.Equal(new[] { Percent(igst) }, PartTaxes(between, 1000.00m, SaleDate));
    }

    [Theory(DisplayName = "Notification 1/2017-CT(R) and IT(R) para (i), (iii), (v), (vi): 5%, 18%, 3% and 0.25% from 1 July 2017")]
    [InlineData("cgst-sgst-5", "igst-5", "2.5", "5")]
    [InlineData("cgst-sgst-18", "igst-18", "9", "18")]
    [InlineData("cgst-sgst-3", "igst-3", "1.5", "3")]
    [InlineData("cgst-sgst-0.25", "igst-0.25", "0.125", "0.25")]
    public void RatesSince2017(string within, string between, string half, string igst)
    {
        var start = new DateTime(2017, 7, 1);

        Assert.All(Code(within).Parts, p => Assert.Equal(Percent(half), Rules.Part(p.PartId)!.PercentOn(start)));
        Assert.Equal(Percent(igst), Rules.Part(Code(between).Parts[0].PartId)!.PercentOn(start));
    }

    [Theory(DisplayName = "Notification 1/2017-CT(R) and IT(R): 12% and 28% until Notification 9/2025-CT(R) took effect on 22 September 2025")]
    [InlineData("cgst-sgst-12", "igst-12", "60.00", "120.00")]
    [InlineData("cgst-sgst-28", "igst-28", "140.00", "280.00")]
    public void OldSlabs_ForSalesBefore22September2025(string within, string between, string eachHalf, string igst)
    {
        var date = new DateTime(2025, 9, 21);

        Assert.Equal(TaxCodeRule.HomeRegion, Code(within).Within);
        Assert.Equal(TaxCodeRule.OtherRegion, Code(between).Within);
        Assert.False(Code(within).IsDefault);
        Assert.Contains("to 21 Sep 2025", Code(within).Name);
        Assert.Equal(new[] { Percent(eachHalf), Percent(eachHalf) }, PartTaxes(within, 1000.00m, date));
        Assert.Equal(new[] { Percent(igst) }, PartTaxes(between, 1000.00m, date));
    }

    [Theory(DisplayName = "Notification 9/2025-CT(R) para 2: the 40% and 1.5% rates start on 22 September 2025")]
    [InlineData("cgst-sgst-40", "igst-40")]
    [InlineData("cgst-sgst-1.5", "igst-1.5")]
    public void NewRatesStartOn22September2025(string within, string between)
    {
        foreach (string partId in Code(within).Parts.Select(p => p.PartId).Append(Code(between).Parts[0].PartId))
        {
            Assert.Null(Rules.Part(partId)!.PercentOn(new DateTime(2025, 9, 21)));
            Assert.NotNull(Rules.Part(partId)!.PercentOn(new DateTime(2025, 9, 22)));
        }
    }

    [Theory(DisplayName = "Notification 20/2019 and 3/2022-CT(R), then 15/2025-CT(R): hotel rooms up to 7,500 a night go from CGST 6% to 2.5% on 22 September 2025")]
    [InlineData("2025-09-21", "60.00")]
    [InlineData("2025-09-22", "25.00")]
    [InlineData("2027-02-15", "25.00")]
    public void HotelRateChange(string date, string eachHalf)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);
        TaxCodeRule code = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "accommodation");

        Assert.Equal(new[] { Percent(eachHalf), Percent(eachHalf) }, PartTaxes(code.Id, 1000.00m, day));
        Assert.Contains("7,500", code.Name);
    }

    [Fact(DisplayName = "Notification 3/2022-CT(R) para (II): the 12% hotel rate covers every room up to 7,500 from 18 July 2022")]
    public void HotelRateFrom2022()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "accommodation");

        Assert.Equal(new[] { 60.00m, 60.00m }, PartTaxes(code.Id, 1000.00m, new DateTime(2022, 7, 18)));
    }

    [Fact(DisplayName = "Notification 20/2019-CT(R) item 7(ii) and 19/2019-IT(R): restaurant service at CGST 2.5% + SGST 2.5%, or IGST 5%")]
    public void RestaurantMeals()
    {
        TaxCodeRule within = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "restaurantMeals" && c.Within == TaxCodeRule.HomeRegion);
        TaxCodeRule between = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "restaurantMeals" && c.Within == TaxCodeRule.OtherRegion);

        Assert.Equal(new[] { 25.00m, 25.00m }, PartTaxes(within.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { 50.00m }, PartTaxes(between.Id, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "Notification 9/2025-CT(R) Schedule I, medicaments of heading 3004: 5%")]
    public void Medicine()
    {
        TaxCodeRule within = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "medicine" && c.Within == TaxCodeRule.HomeRegion);
        TaxCodeRule between = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "medicine" && c.Within == TaxCodeRule.OtherRegion);

        Assert.Equal(TaxTreatment.Reduced, within.Treatment);
        Assert.Equal(new[] { 25.00m, 25.00m }, PartTaxes(within.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { 50.00m }, PartTaxes(between.Id, 1000.00m, SaleDate));
    }

    [Theory(DisplayName = "Notification 1/2017-CT(R) and IT(R) Schedule II S. No. 63, then 9/2025 Schedule I: medicaments of heading 3004 go from 12% to 5% on 22 September 2025")]
    [InlineData("2025-09-21", "60.00", "120.00")]
    [InlineData("2025-09-22", "25.00", "50.00")]
    public void MedicineRateChange(string date, string eachHalf, string igst)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);
        TaxCodeRule within = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "medicine" && c.Within == TaxCodeRule.HomeRegion);
        TaxCodeRule between = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "medicine" && c.Within == TaxCodeRule.OtherRegion);

        Assert.Equal(new[] { Percent(eachHalf), Percent(eachHalf) }, PartTaxes(within.Id, 1000.00m, day));
        Assert.Equal(new[] { Percent(igst) }, PartTaxes(between.Id, 1000.00m, day));
    }

    [Theory(DisplayName = "Notification 1/2017-CT(R) and IT(R) Schedule IV S. No. 166, then 9/2025 Schedule II S. No. 533 to 539: motor cars of heading 8703 bought go from 28% to 18% on 22 September 2025")]
    [InlineData("2025-09-21", "140.00", "280.00")]
    [InlineData("2025-09-22", "90.00", "180.00")]
    public void VehiclesRateChange(string date, string eachHalf, string igst)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);
        TaxCodeRule within = Rules.Codes.Single(c => c.PurchaseKind == "vehicles" && c.Within == TaxCodeRule.HomeRegion);
        TaxCodeRule between = Rules.Codes.Single(c => c.PurchaseKind == "vehicles" && c.Within == TaxCodeRule.OtherRegion);

        Assert.Equal(new[] { Percent(eachHalf), Percent(eachHalf) }, PartTaxes(within.Id, 1000.00m, day));
        Assert.Equal(new[] { Percent(igst) }, PartTaxes(between.Id, 1000.00m, day));
    }

    [Theory(DisplayName = "Notification 10/2025-CT(R) (books 4901, newspapers 4902) and 12/2017-CT(R) entries 12, 66, 74 as amended by 4/2022: exempt")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ForSales && c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "CGST Act s.9(1) and IGST Act s.5(1): alcoholic liquor for human consumption is outside GST")]
    public void Alcohol_OutsideGst()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ForSales && c.ProductKind == "alcohol");

        Assert.Equal(TaxTreatment.OutOfScope, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "CGST Act s.9(2): petrol, diesel, natural gas and aviation fuel carry no GST, so fuel bought has none")]
    public void Fuel_OutsideGst()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "fuel");

        Assert.Equal(TaxTreatment.OutOfScope, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "IGST Act s.16 and CGST Rules r.46 proviso as amended by Notification 17/2017-CT: exports are zero-rated and the invoice carries the bond or LUT wording; exempt supplies have their own code")]
    public void ZeroRatedAndExempt()
    {
        TaxCodeRule export = Code(Rules.PlaceOfSupply.ExportCode);

        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.Equal("SUPPLY MEANT FOR EXPORT/SUPPLY TO SEZ UNIT OR SEZ DEVELOPER FOR AUTHORISED OPERATIONS UNDER BOND OR LETTER OF UNDERTAKING WITHOUT PAYMENT OF INTEGRATED TAX", export.InvoiceNote);
        Assert.Equal(TaxTreatment.Exempt, Code("exempt").Treatment);
        Assert.Empty(Code("exempt").Parts);
    }

    [Theory(DisplayName = "CGST Act s.17(5)(b)(i) food and beverages, (a) passenger motor vehicles, (h) gifts: no input tax credit, within the State and from another State")]
    [InlineData("meals", "2.5", "5")]
    [InlineData("vehicles", "9", "18")]
    [InlineData("gifts", "9", "18")]
    public void BlockedPurchases(string kind, string half, string igst)
    {
        TaxCodeRule within = Rules.Codes.Single(c => c.PurchaseKind == kind && c.Within == TaxCodeRule.HomeRegion);
        TaxCodeRule between = Rules.Codes.Single(c => c.PurchaseKind == kind && c.Within == TaxCodeRule.OtherRegion);

        foreach (TaxCodeRule code in new[] { within, between })
        {
            Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
            Assert.False(code.ForSales);
            Assert.All(code.Parts, p => Assert.Equal(0m, p.ClaimableShare));
        }

        Assert.All(within.Parts, p => Assert.Equal(Percent(half), Rules.Part(p.PartId)!.PercentOn(SaleDate)));
        Assert.Equal(Percent(igst), Rules.Part(Assert.Single(between.Parts).PartId)!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "CGST Act s.16 and 17: other purchases, including business travel and phones, are fully claimable")]
    public void OtherPurchases_FullyClaimable()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "travel" or "phone" or "capital" or "general");
        Assert.All(Rules.Parts, p => Assert.Equal(1m, p.ClaimableShare));
    }

    [Fact(DisplayName = "Notification 10/2017-IT(R) entry 1: the buyer pays IGST of 1,800.00 on services of 10,000.00 from abroad, and claims it back")]
    public void ImportedServices_ReverseCharge()
    {
        TaxCodeRule code = Code(Rules.PlaceOfSupply.ImportedServicesCode!);

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(new[] { 1800.00m }, PartTaxes(code.Id, 10000.00m, SaleDate));
        Assert.Equal(new[] { "IGST" }, PartNames(code.Id));
        Assert.Null(Assert.Single(code.Parts).ClaimableShare);
    }

    [Fact(DisplayName = "Notification 13/2017-CT(R), CGST Act s.9(3): notified services bought in India are taxed on the buyer, CGST + SGST or IGST")]
    public void DomesticReverseCharge()
    {
        TaxCodeRule within = Code("reverse-charge-cgst-sgst");
        TaxCodeRule between = Code("reverse-charge-igst");

        Assert.Equal((TaxTreatment.ReverseCharge, TaxCodeRule.HomeRegion), (within.Treatment, within.Within));
        Assert.Equal((TaxTreatment.ReverseCharge, TaxCodeRule.OtherRegion), (between.Treatment, between.Within));
        Assert.False(within.ForSales);
        Assert.Equal(new[] { 90.00m, 90.00m }, PartTaxes(within.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { 180.00m }, PartTaxes(between.Id, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "N 11/2017-CT(R) S.No. 9(iii)(a), as left by N 15/2025-CT(R) and N 15/2025-IT(R): a goods transport agency's freight under reverse charge is 2.5% CGST + 2.5% SGST or 5% IGST")]
    public void GoodsTransportReverseCharge()
    {
        TaxCodeRule within = Code("reverse-charge-gta-cgst-sgst");
        TaxCodeRule between = Code("reverse-charge-gta-igst");

        Assert.Equal((TaxTreatment.ReverseCharge, TaxCodeRule.HomeRegion), (within.Treatment, within.Within));
        Assert.Equal((TaxTreatment.ReverseCharge, TaxCodeRule.OtherRegion), (between.Treatment, between.Within));
        Assert.False(within.ForSales || between.ForSales);
        Assert.Equal(new[] { 25.00m, 25.00m }, PartTaxes(within.Id, 1000.00m, SaleDate));
        Assert.Equal(new[] { 50.00m }, PartTaxes(between.Id, 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "CGST Rules r.46(p): a sale whose tax the buyer pays under reverse charge says so on the invoice")]
    public void ReverseChargeSaleNote()
    {
        TaxCodeRule code = Code("reverse-charge-sale");

        Assert.False(code.ForPurchases);
        Assert.Empty(code.Parts);
        Assert.Equal("Tax is payable on reverse charge basis", code.InvoiceNote);
    }

    [Fact(DisplayName = "IGST Act s.5(1) proviso, s.14 and Notification 10/2017-IT(R): imports taxed at customs, foreign online services to consumers taxed on the seller, other services reverse-charged")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, foreign.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
    }

    [Fact(DisplayName = "IGST Act s.10(1), 12(2), 12(3)(b), 13(2): goods and services are supplied where the customer is; hotel rooms where the hotel is")]
    public void PlaceOfSupplyRules()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal("export", place.BusinessServicesAbroadCode);
        PlaceException hotel = Assert.Single(place.Exceptions);
        Assert.Equal("accommodation", hotel.ProductKind);
        Assert.Equal(PlaceOfSupplyRule.Business, hotel.Place);
    }

    [Theory(DisplayName = "IGST Act s.7 and s.8: within the seller's State CGST + SGST, another State IGST; State names compared ignoring case and spaces")]
    [InlineData("Maharashtra", "IN:cgst-sgst-18")]
    [InlineData("  maharashtra ", "IN:cgst-sgst-18")]
    [InlineData("Karnataka", "IN:igst-18")]
    [InlineData("Delhi", "IN:igst-18")]
    public void PlaceOfSupply_SaleWithinIndia(string state, string expected)
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string customer = AddCustomer(data, "India", state);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
        Assert.Equal("in-gst", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Theory(DisplayName = "IGST Act s.13(2) and s.16: goods and services to a business or a consumer abroad are zero-rated exports")]
    [InlineData(false, null, true)]
    [InlineData(true, null, true)]
    [InlineData(true, "12-3456789", true)]
    [InlineData(false, "12-3456789", false)]
    public void PlaceOfSupply_CustomerAbroad(bool isService, string? taxNumber, bool owedInTexas)
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string customer = AddCustomer(data, "United States", "Texas", taxNumber);
        SalesTaxRulesService rules = SalesTaxTestRules.Every();

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(SaleDate, customer, null, isService));

        Assert.Equal("IN:export", choice.CodeId);
        Assert.Equal(owedInTexas, choice.Unregistered);
        Assert.Equal(owedInTexas ? "US" : "IN", choice.Place.Country);
    }

    [Fact(DisplayName = "IGST Act s.12(3)(b): a hotel room booked by a guest from another State is taxed in the hotel's State")]
    public void PlaceOfSupply_HotelRoom()
    {
        CompanyData data = Company("Goa", Registration("regular"));
        string guest = AddCustomer(data, "India", "Karnataka");
        data.Products.Add(new Product { Id = "prd-1", Name = "Hotel room", ItemType = "Service", TaxKind = "accommodation" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, guest, "prd-1", true));

        Assert.Equal("IN:hotel-cgst-sgst", choice.CodeId);
        Assert.Equal("GA", choice.Place.Region);
    }

    [Theory(DisplayName = "IGST Act s.7 and s.8: a purchase from a supplier in the buyer's State carries CGST + SGST, from another State IGST")]
    [InlineData("Maharashtra", "IN:cgst-sgst-18")]
    [InlineData("Gujarat", "IN:igst-18")]
    public void Purchase_WithinIndia(string state, string expected)
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string supplier = AddSupplier(data, "India", state);

        Assert.Equal(expected, Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, false)).CodeId);
    }

    [Theory(DisplayName = "CGST Act s.17(5)(b)(i): meals bought within the State or from another State take the blocked meals codes")]
    [InlineData("Maharashtra", "IN:meals-cgst-sgst")]
    [InlineData("Gujarat", "IN:meals-igst")]
    public void Purchase_Meals(string state, string expected)
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string supplier = AddSupplier(data, "India", state);
        data.Categories.Add(new Category { Id = "cat-1", Name = "Meals", Type = CategoryType.Expense, PurchaseKind = "meals" });

        Assert.Equal(expected, Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, "cat-1", false)).CodeId);
    }

    [Fact(DisplayName = "Notification 10/2017-IT(R) entry 1: a service bought from abroad starts on the reverse-charge IGST code")]
    public void Purchase_ServiceFromAbroad()
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string supplier = AddSupplier(data, "United States", "California");

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier, null, null, true));

        Assert.Equal("IN:import-services-igst-18", choice.CodeId);
    }

    [Fact(DisplayName = "CGST Act s.10(4) and r.5(1)(f): a composition dealer collects no tax, so every sale starts on the bill of supply code")]
    public void Composition_SalesCode()
    {
        CompanyData data = Company("Maharashtra", Registration("composition"));
        string local = AddCustomer(data, "India", "Maharashtra");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, local, null, false));
        TaxCodeRule code = Code("composition");

        Assert.Equal("IN:composition", choice.CodeId);
        Assert.Equal("composition", Composition.DefaultSalesCode);
        Assert.Equal(new[] { 0.00m }, PartTaxes("composition", 1000.00m, SaleDate));
        Assert.False(code.ForPurchases);
        Assert.Equal("composition taxable person, not eligible to collect tax on supplies", code.InvoiceNote);
    }

    [Fact(DisplayName = "CGST Rules r.7 table and the GST Council composition levy flyer: 1% manufacturers, 5% restaurants, 1% traders, 6% under s.10(2A), on turnover before tax")]
    public void Composition_Method()
    {
        FilingMethodRule method = Composition;

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxExcluded, method.Base);
        Assert.False(method.ClaimsCapitalPurchases);
        Assert.False(method.ClaimsReverseCharge);
        Assert.Null(method.CreditPercent);
        Assert.Null(method.DominantShare);
        Assert.Equal(1m, CompositionRow("manufacturer", SaleDate).Percent);
        Assert.Equal(5m, CompositionRow("restaurant", SaleDate).Percent);
        Assert.Equal(1m, CompositionRow("trader", SaleDate).Percent);
        Assert.Equal(6m, CompositionRow("services", SaleDate).Percent);
        Assert.Contains("composition", Rules.Agency("in-gst")!.FilingMethods);
    }

    [Fact(DisplayName = "Worked by hand from r.7 row 3: a trader's April to June 2027 sales of 4,00,000.00 owe 4,000.00 at 1%")]
    public void Composition_TraderQuarter_ByHand()
    {
        TaxRegistration reg = SalesTaxSchemesTests.Registration("IN", "in-gst", "composition", "trader");
        CompanyData data = SalesTaxSchemesTests.Company("India", "Maharashtra", "INR", reg);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IN");
        SalesTaxSchemesTests.Sale(data, rules, "IN:composition", 150000.00m, new DateTime(2027, 4, 20), "INR");
        SalesTaxSchemesTests.Sale(data, rules, "IN:composition", 250000.00m, new DateTime(2027, 6, 10), "INR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Quarter(2027, 4), rules: rules);

        Assert.Equal(4000.00m, amounts.Scheme!.Remittance);
        Assert.Equal(0m, amounts.Scheme.Credit);
        Assert.Equal(4000.00m, amounts.Owed);
    }

    [Fact(DisplayName = "Worked by hand from r.7 row 2: a restaurant's sales of 2,50,000.00 owe 12,500.00 at 5%")]
    public void Composition_RestaurantQuarter_ByHand()
    {
        TaxRegistration reg = SalesTaxSchemesTests.Registration("IN", "in-gst", "composition", "restaurant");
        CompanyData data = SalesTaxSchemesTests.Company("India", "Karnataka", "INR", reg);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IN");
        SalesTaxSchemesTests.Sale(data, rules, "IN:composition", 250000.00m, new DateTime(2027, 8, 5), "INR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Quarter(2027, 7), rules: rules);

        Assert.Equal(12500.00m, amounts.Scheme!.Remittance);
        Assert.Equal(12500.00m, amounts.Owed);
    }

    [Fact(DisplayName = "Worked by hand from r.7 row 4 (s.10(2A)): services of 1,23,456.78 owe 7,407.41 at 6%")]
    public void Composition_ServicesQuarter_ByHand()
    {
        TaxRegistration reg = SalesTaxSchemesTests.Registration("IN", "in-gst", "composition", "services");
        CompanyData data = SalesTaxSchemesTests.Company("India", "Kerala", "INR", reg);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IN");
        SalesTaxSchemesTests.Sale(data, rules, "IN:composition", 123456.78m, new DateTime(2027, 11, 30), "INR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Quarter(2027, 10), rules: rules);

        Assert.Equal(7407.41m, amounts.Scheme!.Remittance);
        Assert.Equal(7407.41m, amounts.Owed);
    }

    [Fact(DisplayName = "CGST Rules r.61(1)(i): monthly GSTR-3B is due on the 20th of the next month")]
    public void MonthlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 2, 20), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 3, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2028, 1, 20), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 12, 31), SalesTaxFrequency.Monthly));
    }

    [Fact(DisplayName = "CGST Rules r.61(1)(ii) table row 1: quarterly GSTR-3B is due on the 22nd of the month after the quarter")]
    public void QuarterlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 7, 22), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 6, 30), SalesTaxFrequency.Quarterly, filingMethodId: "regular"));
        Assert.Equal(new DateTime(2027, 10, 22), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 9, 30), SalesTaxFrequency.Quarterly));
    }

    [Fact(DisplayName = "CGST Rules r.62(1)(i) and GST portal CMP-08 FAQ: a composition dealer's CMP-08 is due on the 18th of the month after the quarter")]
    public void CompositionDueDates()
    {
        Assert.Equal(new DateTime(2027, 7, 18), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 6, 30), SalesTaxFrequency.Quarterly, filingMethodId: "composition"));
        Assert.Equal(new DateTime(2027, 10, 18), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 9, 30), SalesTaxFrequency.Quarterly, filingMethodId: "composition"));
        Assert.Equal(new DateTime(2028, 1, 18), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 12, 31), SalesTaxFrequency.Quarterly, filingMethodId: "composition"));
        Assert.Equal(new DateTime(2027, 4, 18), SalesTaxDueDates.For(Rules, "in-gst", new DateTime(2027, 3, 31), SalesTaxFrequency.Quarterly, filingMethodId: "composition"));
    }

    [Fact(DisplayName = "CGST Act s.39(1) and r.61: monthly or quarterly returns over a financial year from April")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("in-gst")!;

        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly }, agency.Frequencies.OrderBy(f => f));
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(4, agency.DefaultYearStartMonth);
        Assert.Equal("INR", agency.Currency);
    }

    [Fact(DisplayName = "CGST Act s.12 and 13: tax falls due at the invoice or the payment, whichever is first, so there is no cash basis")]
    public void NoCashBasis()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
    }

    [Fact(DisplayName = "Legal Metrology rules (Delhi Weights and Measures FAQ 11): packaged goods show the maximum retail price inclusive of all taxes")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        decimal sales = Round(1180.00m / 1.18m);

        Assert.Equal(1000.00m, sales);
        Assert.Equal(new[] { 90.00m, 90.00m }, PartTaxes("cgst-sgst-18", sales, SaleDate));
    }

    [Fact(DisplayName = "CGST Act s.22(1): register once turnover in a financial year passes 20 lakh rupees")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("in-gst", threshold.AgencyId);
        Assert.Equal(2_000_000m, threshold.Amount);
        Assert.Equal("INR", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Null(threshold.Region);
        Assert.Contains("20,00,000", threshold.Text);
        Assert.Contains("40,00,000", threshold.Text);
        Assert.Contains("10,00,000", threshold.Text);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal(new DateTime(2026, 12, 29), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }

    [Theory(DisplayName = "A product's own GST rate picks its sale code: CGST + SGST inside the State, IGST to another State, the bill of supply codes when exempt or nil-rated")]
    [InlineData(18.0, false, "Maharashtra", "IN:cgst-sgst-18")]
    [InlineData(18.0, false, "Goa", "IN:igst-18")]
    [InlineData(5.0, false, "Maharashtra", "IN:cgst-sgst-5")]
    [InlineData(5.0, false, "Gujarat", "IN:igst-5")]
    [InlineData(1.5, false, "Maharashtra", "IN:cgst-sgst-1.5")]
    [InlineData(0.0, false, "Maharashtra", "IN:nil-rated")]
    [InlineData(18.0, true, "Goa", "IN:exempt")]
    public void ProductRate_PicksSaleCode(double rate, bool exempt, string state, string expected)
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string customer = AddCustomer(data, "India", state, "27AAJFC8821P1ZT");
        data.Products.Add(new Product { Id = "prd-1", Name = "Cotton curtain", India = new ProductIndia { HsnCode = "6303", GstRate = (decimal)rate, IsExempt = exempt } });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal(expected, choice.CodeId);
        Assert.Equal("in-gst", choice.OwedToAgencyId);
    }

    [Fact(DisplayName = "CGST Act s.10(4): a composition dealer's sale stays on the bill of supply code whatever the product's rate")]
    public void ProductRate_Composition()
    {
        CompanyData data = Company("Maharashtra", Registration("composition"));
        string customer = AddCustomer(data, "India", "Maharashtra");
        data.Products.Add(new Product { Id = "prd-1", Name = "Office chair", India = new ProductIndia { HsnCode = "9401", GstRate = 18m } });

        Assert.Equal("IN:composition", Chooser(data).ForSale(new SaleContext(SaleDate, customer, "prd-1", false)).CodeId);
    }

    [Fact(DisplayName = "IGST Act s.12(3)(b): a hotel room keeps its own rule over the GST rate, so a guest from another State still pays CGST + SGST")]
    public void ProductRate_KindComesFirst()
    {
        CompanyData data = Company("Goa", Registration("regular"));
        string guest = AddCustomer(data, "India", "Karnataka");
        data.Products.Add(new Product { Id = "prd-1", Name = "Hotel room", ItemType = "Service", TaxKind = "accommodation", India = new ProductIndia { HsnCode = "9963", GstRate = 5m } });

        Assert.Equal("IN:hotel-cgst-sgst", Chooser(data).ForSale(new SaleContext(SaleDate, guest, "prd-1", true)).CodeId);
    }

    [Fact(DisplayName = "IGST Act s.16: a product sold abroad is a zero-rated export whatever its GST rate")]
    public void ProductRate_Export()
    {
        CompanyData data = Company("Maharashtra", Registration("regular"));
        string customer = AddCustomer(data, "United States", "Texas");
        data.Products.Add(new Product { Id = "prd-1", Name = "Teak dining table", India = new ProductIndia { HsnCode = "9403", GstRate = 18m, IsExempt = true } });
        SalesTaxRulesService rules = SalesTaxTestRules.Every();

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(SaleDate, customer, "prd-1", false));

        Assert.Equal("IN:export", choice.CodeId);
    }

    private static SalesTaxPeriods.Period Quarter(int year, int firstMonth)
    {
        var start = new DateTime(year, firstMonth, 1);
        return new SalesTaxPeriods.Period(start, start.AddMonths(3).AddDays(-1), start.AddMonths(4).AddDays(-1));
    }

    private static TaxRegistration Registration(string method) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = "IN", AgencyId = "in-gst", IsHome = true, FilingMethodId = method };

    private static CompanyData Company(string state, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        data.Settings.Company.ProvinceState = state;
        data.Settings.Localization.Currency = "INR";
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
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

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("IN");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }
}
