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

public class GhRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("GH");

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount) => Parts(codeId, amount, SaleDate);

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"GH has no code {codeId}.");
        return code.Parts.Select(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            decimal tax = Math.Round(amount * part.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
            return (part.Id, part.AgencyId, tax);
        }).ToList();
    }

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "gh-gra", periodEnd, frequency)!.Value;

    [Fact(DisplayName = "GRA VAT page: selling price GHS 1,000 gives NHIL 25, GETFund 25, VAT 150")]
    public void StandardSale_GraPageExample()
    {
        var parts = Parts("standard", 1000.00m);

        Assert.Equal(6, parts.Count);
        Assert.Equal(("gh-covid", "gh-gra", 0.00m), parts.Single(p => p.PartId == "gh-covid"));
        Assert.Equal(0.00m, parts.Single(p => p.PartId == "gh-nhil-2023").Amount);
        Assert.Equal(0.00m, parts.Single(p => p.PartId == "gh-getfund-2023").Amount);
        Assert.Equal(("gh-vat", "gh-gra", 150.00m), parts.Single(p => p.PartId == "gh-vat"));
        Assert.Equal(("gh-nhil", "gh-gra", 25.00m), parts.Single(p => p.PartId == "gh-nhil"));
        Assert.Equal(("gh-getfund", "gh-gra", 25.00m), parts.Single(p => p.PartId == "gh-getfund"));
        Assert.Equal(200.00m, parts.Sum(p => p.Amount));
    }

    [Fact(DisplayName = "GRA Guidelines for Act 1151 p.1 to 2, Illustration 1: GHS 100,000 gives levies 5,000 and VAT 15,000")]
    public void StandardSale_GuidelinesIllustration()
    {
        var parts = Parts("standard", 100000.00m);

        Assert.Equal(15000.00m, parts.Single(p => p.PartId == "gh-vat").Amount);
        Assert.Equal(5000.00m, parts.Single(p => p.PartId == "gh-nhil").Amount + parts.Single(p => p.PartId == "gh-getfund").Amount);
        Assert.Equal(20000.00m, parts.Sum(p => p.Amount));
    }

    [Fact(DisplayName = "Hand case from Act 1151 s.3 and GRA VAT page: GHS 19.99 at 15% and 2.5% and 2.5%")]
    public void StandardSale_RoundsEachPart()
    {
        // 19.99 x 15% = 2.9985 and 19.99 x 2.5% = 0.49975, each rounded half up per part.
        var parts = Parts("standard", 19.99m);

        Assert.Equal(3.00m, parts.Single(p => p.PartId == "gh-vat").Amount);
        Assert.Equal(0.50m, parts.Single(p => p.PartId == "gh-nhil").Amount);
        Assert.Equal(0.50m, parts.Single(p => p.PartId == "gh-getfund").Amount);
    }

    [Fact(DisplayName = "Act 1151 s.3: the VAT rate is 15 percent from 1 January 2026; GRA notice: NHIL and GETFund 2.5 percent each")]
    public void Rates_StartWithTheNewAct()
    {
        foreach ((string id, decimal percent) in new[] { ("gh-vat", 15m), ("gh-nhil", 2.5m), ("gh-getfund", 2.5m) })
        {
            TaxPartRule part = Rules.Part(id)!;
            Assert.Equal(percent, part.PercentOn(new DateTime(2026, 1, 1)));
            Assert.Equal(percent, part.PercentOn(new DateTime(2027, 6, 30)));
        }
    }

    [Fact(DisplayName = "GRA amendments page (Act 1087): VAT 15 percent from 1 January 2023, charged on the price plus the 6 percent of levies, so 15.9 percent of the price")]
    public void Rates_BeforeTheNewAct()
    {
        Assert.Null(Rules.Part("gh-vat")!.PercentOn(new DateTime(2022, 12, 31)));
        foreach ((string id, decimal percent) in new[] { ("gh-vat", 15.9m), ("gh-nhil-2023", 2.5m), ("gh-getfund-2023", 2.5m), ("gh-nhil", 0m), ("gh-getfund", 0m) })
        {
            TaxPartRule part = Rules.Part(id)!;
            Assert.Equal(percent, part.PercentOn(new DateTime(2023, 1, 1)));
            Assert.Equal(percent, part.PercentOn(new DateTime(2025, 12, 31)));
        }
    }

    [Fact(DisplayName = "GRA VAT page, computation before reforms: a GHS 1,000 selling price carried levies of 60 and VAT of 159, 1,219 in all")]
    public void StandardSale_GraPageExampleBeforeReforms()
    {
        var parts = Parts("standard", 1000.00m, new DateTime(2025, 12, 31));

        Assert.Equal(159.00m, parts.Single(p => p.PartId == "gh-vat").Amount);
        Assert.Equal(60.00m, parts.Where(p => p.PartId != "gh-vat").Sum(p => p.Amount));
        Assert.Equal(219.00m, parts.Sum(p => p.Amount));
    }

    private static decimal Claimable(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        return code.Parts.Sum(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            decimal tax = Math.Round(amount * part.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
            return tax * (p.ClaimableShare ?? part.ClaimableShare);
        });
    }

    [Fact(DisplayName = "GRA notice and VAT page, VAT Reforms 2026: NHIL and GETFund are input tax deductions from 1 January 2026, so all 200 on a GHS 1,000 purchase is claimable")]
    public void StandardPurchase_From2026_ClaimsVatAndBothLevies()
    {
        Assert.Equal(200.00m, Claimable("standard", 1000.00m, new DateTime(2026, 1, 1)));
        Assert.Equal(200.00m, Claimable("standard", 1000.00m, SaleDate));
    }

    [Fact(DisplayName = "GRA VAT page, computation before reforms: of the 219 on a GHS 1,000 purchase only the VAT of 159 was input tax; the 60 of levies was a cost")]
    public void StandardPurchase_Before2026_ClaimsOnlyTheVat()
    {
        Assert.Equal(159.00m, Claimable("standard", 1000.00m, new DateTime(2025, 6, 30)));
        Assert.Equal(159.00m, Claimable("standard", 1000.00m, new DateTime(2023, 1, 1)));
    }

    [Fact(DisplayName = "GRA VAT page, computation before reforms: a 2025 receipt printing VAT 159, NHIL 25, GETFund 25 and COVID-19 Levy 10 on GHS 1,000 matches the standard code, and only its VAT is claimable")]
    public void ScannedReceipt_Before2026_MatchesTheLinesItPrints()
    {
        var date = new DateTime(2025, 6, 30);
        SalesTaxRulesService service = SalesTaxTestRules.Service("GH");
        var data = new CompanyData();
        data.Settings.Company.Country = "Ghana";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "GH", AgencyId = "gh-gra", IsHome = true });
        var catalog = new TaxCodeCatalog(data, service);

        var (codeId, parts) = ScannedTaxMatcher.Match(
            [new ScannedTaxLine("VAT", 159.00m, null), new ScannedTaxLine("NHIL", 25.00m, null),
             new ScannedTaxLine("GETFund", 25.00m, null), new ScannedTaxLine("COVID-19 Levy", 10.00m, null)],
            catalog.ForPurchases(date), catalog.Resolve("GH:standard", date), 219.00m, 1000.00m, service);

        Assert.Equal("GH:standard", codeId);
        Assert.Equal(25.00m, Assert.Single(parts, p => p.PartId == "gh-nhil-2023").Amount);
        Assert.Equal(219.00m, parts.Sum(p => p.Amount));
        var expense = new Expense { Id = "EXP-1", Date = date, Amount = 1000.00m, TaxAmount = 219.00m, Total = 1219.00m, TaxCodeId = codeId, TaxParts = parts };
        Assert.Equal(159.00m, PurchaseTax.Claimable(expense, PurchaseTax.RuleFor(data, service)));
    }

    [Theory(DisplayName = "Act 1151 s.50 p.38 to 39: no input tax on motor vehicles, spare parts, restaurant, meals and hotel expenses")]
    [InlineData("meals", "meals")]
    [InlineData("entertainment", "entertainment")]
    [InlineData("vehicles", "vehicles")]
    public void RestrictedPurchaseKinds_NothingClaimable(string codeId, string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == kind);

        Assert.Equal(codeId, code.Id);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(6, code.Parts.Count);
        Assert.All(code.Parts, p => Assert.Equal(0m, p.ClaimableShare));
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Act 1151 s.35 and 36: exempt, zero-rated and export codes carry no tax")]
    public void ExemptAndZeroRatedCodes()
    {
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        TaxCodeRule export = Rules.Code("export")!;
        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.False(export.ForPurchases);
        Assert.All(new[] { "exempt", "zero", "export", "none" }, id => Assert.Empty(Rules.Code(id)!.Parts));
    }

    [Theory(DisplayName = "Act 1151 First Schedule p.72 to 77: these supplies are exempt")]
    [InlineData("newspapers")]
    [InlineData("medicine")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("financialServices")]
    [InlineData("residentialRent")]
    [InlineData("freshProduce")]
    [InlineData("medicalDevices")]
    [InlineData("passengerTransport")]
    public void ExemptProductKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
    }

    [Theory(DisplayName = "Act 1151 First Schedule paras 2, 11 and 13 p.72 to 76: raw produce grown in Ghana, medical supplies and passenger transport by road, rail or water sold in Ghana start with their exempt codes")]
    [InlineData("freshProduce", "GH:fresh-produce")]
    [InlineData("medicalDevices", "GH:medical-supplies")]
    [InlineData("passengerTransport", "GH:passenger-transport")]
    public void ExemptKindSales_StartWithTheirCodes(string kind, string expected)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("GH", null, ["gh-gra"], "Ghana", null, kind, SaleDate);

        Assert.Equal(expected, choice.CodeId);
    }

    [Fact(DisplayName = "Act 1151 First Schedule para 15 p.77: petrol, diesel, LPG and kerosene are exempt, so fuel bought in Ghana starts with a code that has no VAT or levies to claim")]
    public void FuelPurchase_IsExempt()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "fuel");
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForSales);

        SalesTaxRulesService service = SalesTaxTestRules.Service("GH");
        var data = new CompanyData();
        data.Settings.Company.Country = "Ghana";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "GH", AgencyId = "gh-gra", IsHome = true });
        data.Suppliers.Add(new Supplier { Id = "sup-1", Address = new Address { Country = "Ghana" } });
        data.Categories.Add(new Category { Id = "cat-1", Name = "Fuel", Type = CategoryType.Expense, PurchaseKind = "fuel" });

        TaxChoice choice = new TaxCodeChooser(data, new TaxCodeCatalog(data, service), service).ForPurchase(new PurchaseContext(SaleDate, "sup-1", null, "cat-1", false));

        Assert.Equal("GH:fuel", choice.CodeId);
    }

    [Fact(DisplayName = "Act 1151 s.59(5) p.46: a monthly return is due by the last working day of the next month")]
    public void DueDates_Monthly()
    {
        Assert.Equal(new DateTime(2027, 3, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 2, 28)));
        Assert.Equal(new DateTime(2027, 4, 30), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 5, 31), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 4, 30)));
    }

    [Fact(DisplayName = "Act 1151 s.59(5) p.46 and GRA VAT page: the last working day of a month ending on a Saturday or Sunday is the Friday before")]
    public void DueDates_MonthEndOnAWeekend_MovesToTheFridayBefore()
    {
        Assert.Equal(new DateTime(2027, 1, 29), Due(SalesTaxFrequency.Monthly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 2, 26), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 7, 30), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 6, 30)));
    }

    [Fact(DisplayName = "Act 1151 s.1 definition p.68: the tax period is one calendar month, so monthly is the only frequency")]
    public void OnlyMonthlyReturns()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("gh-gra", agency.Id);
        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
    }

    [Fact(DisplayName = "Act 1177 s.1 p.2: register above GHS 750,000 in 12 months, goods and services")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal("gh-gra", threshold.AgencyId);
        Assert.Null(threshold.Region);
        Assert.Equal(750000m, threshold.Amount);
        Assert.Equal("GHS", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
    }

    [Fact(DisplayName = "Act 1151 has no cash basis: the regular method is the default and the only one with no scheme rate")]
    public void RegularMethodIsTheDefault()
    {
        FilingMethodRule method = Rules.FilingMethods.Single(m => m.Kind == FilingMethodKind.Regular);

        Assert.True(method.IsDefault);
        Assert.False(method.CashBasisAllowed);
        Assert.Single(Rules.FilingMethods);
    }

    [Theory(DisplayName = "GRA Act 1068 notice (1 May 2021) and Act 1151 notice (abolished from 1 January 2026): the COVID-19 Health Recovery Levy is 1 percent from 2021-05-01 to 2025-12-31")]
    [InlineData(2021, 4, 30, null)]
    [InlineData(2021, 5, 1, 1)]
    [InlineData(2025, 12, 31, 1)]
    [InlineData(2026, 1, 1, 0)]
    [InlineData(2027, 6, 30, 0)]
    public void CovidLevy_RunsFromMay2021ToTheEndOf2025(int year, int month, int day, int? percent)
    {
        decimal? actual = Rules.Part("gh-covid")!.PercentOn(new DateTime(year, month, day));

        Assert.Equal(percent.HasValue ? (decimal)percent.Value : (decimal?)null, actual);
    }

    [Fact(DisplayName = "GRA VAT page before-reform example: a GHS 1,000 selling price carried a COVID-19 levy of 10 on 2025-12-31")]
    public void CovidLevy_GraPageExampleAmount()
    {
        decimal levy = Math.Round(1000m * Rules.Part("gh-covid")!.PercentOn(new DateTime(2025, 12, 31))!.Value / 100m, 2, MidpointRounding.AwayFromZero);

        Assert.Equal(10.00m, levy);
    }

    [Fact(DisplayName = "GRA notice: the COVID-19 levy is on the standard code, claimable like the other parts, and owes nothing from 2026")]
    public void CovidLevy_SitsOnTheStandardCode()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Contains(code.Parts, p => p.PartId == "gh-covid");
        Assert.Equal("gh-gra", Rules.Part("gh-covid")!.AgencyId);
    }

    [Fact(DisplayName = "GRA VAT page and notice: the VAT Flat Rate Scheme is eliminated from 1 January 2026, so a registration left on it files by the regular method")]
    public void FlatRateScheme_IsNotOffered()
    {
        Assert.DoesNotContain(Rules.FilingMethods, m => m.Id == "flat-rate");
        Assert.DoesNotContain("flat-rate", Rules.Agency("gh-gra")!.FilingMethods);
        var reg = new TaxRegistration { Id = "gh", Country = "GH", AgencyId = "gh-gra", IsHome = true, FilingMethodId = "flat-rate" };

        Assert.Null(SalesTaxSchemes.MethodOf(reg, SalesTaxTestRules.Service("GH")));
    }

    [Fact(DisplayName = "Act 1151 s.68 p.52: prices are quoted including the tax")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("GHS", Rules.Currency);
    }

    [Fact(DisplayName = "Act 1151 s.41 p.25: goods sent abroad are exports, zero-rated, so goods follow the customer; s.42 p.26: services are supplied at the supplier's place unless a listed service is used by the recipient")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
    }

    [Fact(DisplayName = "Act 1151 s.35 and 36: goods exported to a customer abroad take the zero-rated export code")]
    public void PlaceOfSupply_ExportOfGoods()
    {
        TaxChoice choice = SalesTaxTestRules.SaleTo("GH", "United States", SaleDate);

        Assert.Equal("GH:export", choice.CodeId);
    }

    [Fact(DisplayName = "GRA Guidelines p.7: imported services used for taxable supplies are not imports, so no reverse charge is the default")]
    public void NoDefaultReverseCharge()
    {
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    [Fact(DisplayName = "GRA Guidelines p.7 to 8: services imported for exempt supplies owe VAT 15% and levies 5%, 20,000 on 100,000, paid within 21 days and not claimable (Act 1151 s.49)")]
    public void ImportedServicesForExemptSupplies()
    {
        TaxCodeRule code = Rules.Code("imported-services")!;
        var date = new DateTime(2026, 6, 15);

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.All(code.Parts, p => Assert.Equal(0m, p.ClaimableShare));
        Assert.Equal(20m, code.Parts.Sum(p => Rules.Part(p.PartId)!.PercentOn(date) ?? 0m));
    }

    [Fact(DisplayName = "Act 1151 s.15 p.12: non-resident digital sellers register, goods pay at import, services to businesses are not the seller's tax")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.NotOwed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, sellers.ServicesToBusinesses);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
