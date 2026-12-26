using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class AtRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("AT");

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"AT has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static TaxCodeRule ProductCode(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule PurchaseCode(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("at-fa")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(Math.Min(rule.Day!.Value, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
    }

    // UStG 1994 section 10 (1): tax is 20% of the taxable amount.
    [Fact]
    public void StandardSale_20Percent_UStG10_1()
    {
        Assert.Equal(20.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    // By hand: 1,234.56 x 20% = 246.912, so 246.91.
    [Fact]
    public void StandardSale_RoundsToTheCent()
    {
        Assert.Equal(246.91m, Tax("standard", 1234.56m, SaleDate));
    }

    // UStG 1994 section 10 (2): 10%, and USP "Steuersaetze und Steuerbefreiungen": rent for housing and accommodation at 10%.
    [Theory]
    [InlineData("groceries")]
    [InlineData("restaurantMeals")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("medicine")]
    [InlineData("accommodation")]
    [InlineData("passengerTransport")]
    [InlineData("residentialRent")]
    public void TenPercentKinds_UStG10_2(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(10.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    // UStG 1994 section 10 (3): 13% for art, cinema, circus, live plants and sports admission.
    [Fact]
    public void ThirteenPercentCode_UStG10_3()
    {
        TaxCodeRule code = Rules.Code("reduced-13")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(13.00m, Tax("reduced-13", 100.00m, SaleDate));
        Assert.Equal(26.00m, Tax("reduced-13", 200.00m, SaleDate));
    }

    // UStG 1994 section 10 (1a) and section 28 (69): 4.9% on the Anlage 3 goods from 2026-07-01, 10% before (section 10 (2), Anlage 1).
    [Theory]
    [InlineData(2026, 6, 30, "10.00")]
    [InlineData(2026, 7, 1, "4.90")]
    [InlineData(2027, 2, 15, "4.90")]
    public void StapleFoods_RateChangeOn1July2026(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax("staples", 100.00m, new DateTime(year, month, day)));
    }

    // By hand: 49.90 x 4.9% = 2.4451, so 2.45.
    [Fact]
    public void StapleFoods_RoundsToTheCent()
    {
        Assert.Equal(2.45m, Tax("staples", 49.90m, new DateTime(2026, 12, 21)));
    }

    // The name carries the rate, so the change on 2026-07-01 needs no new code.
    [Fact]
    public void StapleFoods_NameShowsTheRate()
    {
        Assert.Contains("{rate}", Rules.Code("staples")!.Name);
    }

    // UStG 1994 section 6 (1) Z 27: small businesses are exempt, with no input tax claim; the invoice must say an exemption applies (section 11 (1)).
    [Fact]
    public void SmallBusinessCode_ExemptWithNote()
    {
        TaxCodeRule code = Rules.Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Contains("§ 6 Abs. 1 Z 27", code.InvoiceNote);
    }

    // UStG 1994 section 6 (1) Z 8 credit, Z 9 c insurance, Z 11 education, Z 19 doctors, Z 9 a land: exempt, no input tax claim.
    [Theory]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("land")]
    public void ExemptKinds_UStG6(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(code.Id, 100.00m, SaleDate));
    }

    // UStG 1994 section 6 (1) Z 5b, in force 2026-01-01 (section 28 (66) Z 1): contraceptives and monthly hygiene products are exempt with the input tax claim kept.
    [Fact]
    public void HygieneProducts_ZeroRatedFrom2026()
    {
        TaxCodeRule code = Rules.Code("hygiene-zero")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0m, Tax("hygiene-zero", 100.00m, SaleDate));
        Assert.Contains("§ 6 Abs. 1 Z 5b", code.InvoiceNote);
    }

    // UStG 1994 section 12 (2) Z 2 b: no input tax on cars, estate cars and motorcycles.
    [Fact]
    public void CarPurchase_NothingClaimable()
    {
        TaxCodeRule code = PurchaseCode("vehicles");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal("at-vat-standard", part.PartId);
    }

    // UStR 2000 Rz 1925 and 1926: a business meal is all or nothing, and one a restaurant serves with no advertising purpose gives no input tax.
    [Theory]
    [InlineData("meals")]
    [InlineData("entertainment")]
    public void MealsAndEntertainment_NothingClaimableByDefault(string kind)
    {
        TaxCodeRule code = PurchaseCode(kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    // UStR 2000 Rz 1925: when the meal serves advertising and the business reason far outweighs the rest, the input tax is claimable in full.
    [Fact]
    public void AdvertisingMeal_FullyClaimable()
    {
        TaxCodeRule code = Rules.Code("meals-advertising")!;

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Null(part.ClaimableShare);
        Assert.Equal(1m, Rules.Part(part.PartId)!.ClaimableShare);
        Assert.False(code.ForSales);
    }

    // UStG 1994 section 12 (1): ordinary purchases keep the whole input tax.
    [Fact]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("at-vat-standard")!.ClaimableShare);
        Assert.True(Rules.Code("standard")!.ForPurchases);
    }

    // UStG 1994 section 19 (1) second sentence: the recipient owes the tax on services from a business abroad, and claims it back (section 12 (1) Z 3). By hand: 1,000 x 20% = 200.
    [Fact]
    public void ServicesFromAbroad_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(200.00m, Tax("reverse-charge-purchase", 1000.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(code.Parts.Single().ClaimableShare);
        Assert.Equal(1m, Rules.Part(code.Parts.Single().PartId)!.ClaimableShare);
    }

    // UStG 1994 section 11 (1a): the invoice points out that the recipient owes the tax.
    [Fact]
    public void ReverseChargeSale_NoteOnTheInvoice()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("Steuerschuldnerschaft des Leistungsempfängers", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // UStG 1994 section 19 (1a): construction work between contractors is a domestic reverse charge, so the purchase code is not only for foreign suppliers.
    [Fact]
    public void ReverseChargeNameCoversConstructionWork()
    {
        Assert.Contains("Reverse charge", Rules.Code("reverse-charge-purchase")!.Name);
        Assert.Equal(0, Rules.Code("reverse-charge-purchase")!.Parts.Count(p => p.PartId != "at-vat-standard"));
    }

    // UStG 1994 section 21 (1): due on the 15th of the second month after the month, and USP: "Die Zahllast fuer den Monat Mai ist am 15. Juli zu entrichten".
    [Theory]
    [InlineData(2027, 5, 31, 2027, 7, 15)]
    [InlineData(2027, 1, 31, 2027, 3, 15)]
    [InlineData(2026, 12, 31, 2027, 2, 15)]
    public void DueDates_Monthly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    // USP: quarterly returns are due "bis zum 15. Mai, 15. August, 15. November und 15. Februar".
    [Theory]
    [InlineData(2027, 3, 31, 2027, 5, 15)]
    [InlineData(2027, 6, 30, 2027, 8, 15)]
    [InlineData(2027, 9, 30, 2027, 11, 15)]
    [InlineData(2027, 12, 31, 2028, 2, 15)]
    public void DueDates_Quarterly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(py, pm, pd)));
    }

    // USP: the annual return is due "bis 30. Juni des Folgejahres" when filed through FinanzOnline.
    [Fact]
    public void DueDates_Yearly()
    {
        Assert.Equal(new DateTime(2027, 6, 30), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
    }

    // UStG 1994 section 21 (2): a quarter when the previous year's sales were at most EUR 100,000, and a month may be chosen; USP also names the annual return.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("at-fa")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal("EUR", agency.Currency);
        Assert.Null(agency.Region);
    }

    // Every standard part is owed to the one tax office.
    [Fact]
    public void AllPartsOwedToFinanzamtOesterreich()
    {
        Assert.Single(Rules.Agencies);
        Assert.All(Rules.Parts, p => Assert.Equal("at-fa", p.AgencyId));
    }

    // UStG 1994 section 17: cash basis (Istbesteuerung) is available, and there is no flat scheme for the return.
    [Fact]
    public void CashBasisAllowed_NoSimplifiedScheme()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods, m => m.Kind == FilingMethodKind.Regular);

        Assert.Equal("regular", regular.Id);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // UStG 1994 section 6 (1) Z 27 and USP "Kleinunternehmen": EUR 55,000 in the previous and the current calendar year.
    [Fact]
    public void SmallBusinessThreshold_55000()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(55000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("at-fa", threshold.AgencyId);
        Assert.Contains("55,000", threshold.Text);
    }

    // UStG 1994 section 3a (6) and (7), section 7: services to a business at the customer's place, goods at the customer's, exports zero-rated.
    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("zero", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(0m, Tax("zero", 100.00m, SaleDate));
    }

    // UStG 1994 section 3a (13) and section 19 (1): a seller abroad owes Austrian tax on goods and digital services to consumers, and the business customer owes it on services.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule rule = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, rule.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, rule.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, rule.ServicesToBusinesses);
    }

    // Preisauszeichnungsgesetz section 9 (1): prices to consumers include VAT.
    [Fact]
    public void PricesIncludeTax_EuMember()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
    }

    [Fact]
    public void NoTaxCode_OutOfScope()
    {
        TaxCodeRule none = Rules.Code("none")!;

        Assert.Equal(TaxTreatment.OutOfScope, none.Treatment);
        Assert.Empty(none.Parts);
    }

    [Fact]
    public void FileDates_AndSources()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
        Assert.Contains(Rules.Sources, s => s.Url.Contains("Gesetzesnummer=10004873"));
        Assert.Contains(Rules.Sources, s => s.Url.StartsWith("https://www.usp.gv.at/"));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Fact(DisplayName = "USP Ausfuhrlieferung/innergemeinschaftliche Lieferung: goods sold to a business with a UID in another member state are an exempt intra-Community supply, and the invoice says so")]
    public void GoodsToAGermanBusiness_AreAnIntraCommunitySupply()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("AT", null, [Rules.Agencies[0].Id], "Germany", null, null, new DateTime(2027, 3, 15), false, "DE123456789", "DE");
        TaxCodeRule code = Rules.Code("eu-supply")!;

        Assert.Equal("AT:eu-supply", choice.CodeId);
        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal("Steuerfreie innergemeinschaftliche Lieferung", code.InvoiceNote);
    }

    [Fact(DisplayName = "UStG 1994 § 10 (4): 19% for businesses in Jungholz and Mittelberg")]
    public void JungholzMittelberg_19Percent()
    {
        Assert.Equal(19.00m, Tax("jungholz-mittelberg", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("jungholz-mittelberg")!.Treatment);
    }
}
