using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class RoRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("RO");

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"RO has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static TaxCodeRule ProductCode(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule PurchaseCode(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("ro-anaf")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(Math.Min(rule.Day!.Value, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
    }

    // Codul fiscal art. 291 (1): the standard rate is 21%.
    [Fact]
    public void StandardSale_21Percent_Art291_1()
    {
        Assert.Equal(21.00m, Tax("standard", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Standard, Rules.Code("standard")!.Treatment);
        Assert.True(Rules.Code("standard")!.IsDefault);
    }

    // By hand: 1,234.56 x 21% = 259.2576, so 259.26.
    [Fact]
    public void StandardSale_RoundsToTheCent()
    {
        Assert.Equal(259.26m, Tax("standard", 1234.56m, SaleDate));
    }

    // ANAF Brasov table of Legea 141/2025 page 1: 19% from 2017-01-01 (art. 291 (1) b before the change) and 21% in force from 2025-08-01.
    [Theory]
    [InlineData(2025, 7, 31, "19.00")]
    [InlineData(2025, 8, 1, "21.00")]
    [InlineData(2026, 12, 21, "21.00")]
    public void StandardRate_ChangeOn1August2025(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax("standard", 100.00m, new DateTime(year, month, day)));
    }

    // Codul fiscal art. 291 (2): the reduced rate is 11% for medicines, food, restaurants and catering, hotels, books and newspapers.
    [Theory]
    [InlineData("groceries")]
    [InlineData("restaurantMeals")]
    [InlineData("medicine")]
    [InlineData("accommodation")]
    [InlineData("books")]
    [InlineData("newspapers")]
    public void ElevenPercentKinds_Art291_2(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(11.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    // By hand: 49.90 x 11% = 5.489, so 5.49.
    [Fact]
    public void ReducedRate_RoundsToTheCent()
    {
        Assert.Equal(5.49m, Tax("groceries", 49.90m, SaleDate));
    }

    // ANAF Brasov table page 1 and 3: food, medicines, restaurants and hotels were at 9% before 2025-08-01; books and newspapers (former art. 291 (3) a, "fosta cota de 5%") were at 5%.
    [Theory]
    [InlineData("groceries", 2025, 7, 31, "9.00")]
    [InlineData("groceries", 2025, 8, 1, "11.00")]
    [InlineData("restaurantMeals", 2025, 7, 31, "9.00")]
    [InlineData("restaurantMeals", 2025, 8, 1, "11.00")]
    [InlineData("books", 2025, 7, 31, "5.00")]
    [InlineData("books", 2025, 8, 1, "11.00")]
    public void ReducedRates_ChangeOn1August2025(string kind, int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(ProductCode(kind).Id, 100.00m, new DateTime(year, month, day)));
    }

    // The names carry the rate, so the change on 2025-08-01 needs no new code.
    [Fact]
    public void CodeNamesShowTheRate()
    {
        Assert.Contains("{rate}", Rules.Code("standard")!.Name);
        Assert.Contains("{rate}", Rules.Code("groceries")!.Name);
    }

    // Art. 291 (2) b 1: alcoholic drinks are outside the reduced rate, so they take 21%.
    [Fact]
    public void Alcohol_StandardRate()
    {
        TaxCodeRule code = ProductCode("alcohol");

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal(21.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    // Art. 310 (10) b: a business under the small enterprise exemption may not show tax on an invoice, and art. 319 (20) l asks for the provision of the exemption.
    [Fact]
    public void SmallBusinessCode_ExemptWithNote()
    {
        TaxCodeRule code = Rules.Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Contains("art. 310", code.InvoiceNote);
    }

    // Art. 292 (1) a hospital and medical care, (1) f education, (2) a finance, (2) b insurance, (2) e rent, (2) f buildings and land: exempt, with no deduction (art. 297 (4) lists the exemptions that keep it).
    [Theory]
    [InlineData("healthcare", "art. 292 alin. (1) lit. a)")]
    [InlineData("education", "art. 292 alin. (1) lit. f)")]
    [InlineData("financialServices", "art. 292 alin. (2) lit. a)")]
    [InlineData("insurance", "art. 292 alin. (2) lit. b)")]
    [InlineData("residentialRent", "art. 292 alin. (2) lit. e)")]
    [InlineData("land", "art. 292 alin. (2) lit. f)")]
    public void ExemptKinds_Art292(string kind, string article)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(code.Id, 100.00m, SaleDate));
        Assert.Contains(article, code.InvoiceNote);
    }

    // Art. 294 (1) a: goods sent outside the EU are exempt, and art. 297 (4) c keeps the deduction.
    [Fact]
    public void ExportCode_ZeroRated()
    {
        TaxCodeRule code = Rules.Code("zero")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax("zero", 100.00m, SaleDate));
        Assert.Contains("art. 294", code.InvoiceNote);
    }

    // Art. 298 (1): the deduction on road vehicles not used only for business, and on their running costs, is 50%. By hand: 1,000 x 21% = 210, of which 105 is claimable.
    [Theory]
    [InlineData("vehicles")]
    [InlineData("fuel")]
    public void VehiclePurchases_HalfClaimable_Art298_1(string kind)
    {
        TaxCodeRule code = PurchaseCode(kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal("ro-vat-standard", part.PartId);
        Assert.False(code.ForSales);
        Assert.Equal(105.00m, Math.Round(Tax(code.Id, 1000.00m, SaleDate) * part.ClaimableShare!.Value, 2, MidpointRounding.AwayFromZero));
    }

    // Art. 297 (7) b: tax on alcohol and tobacco is not deductible unless they are resold or used to provide services.
    [Fact]
    public void AlcoholAndTobaccoPurchase_NothingClaimable()
    {
        TaxCodeRule code = Rules.Code("no-claim-alcohol-tobacco")!;

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    // Art. 297 (4) a: tax on purchases for taxable operations is deducted in full, and no other limit applies to meals or entertainment.
    [Fact]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("ro-vat-standard")!.ClaimableShare);
        Assert.True(Rules.Code("standard")!.ForPurchases);
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "meals" or "entertainment" or "gifts");
    }

    // Art. 307 (2): the recipient owes the tax on services from a supplier not established in Romania, and art. 326 (2) and art. 331 (3) show it as both collected and deducted. By hand: 1,000 x 21% = 210.
    [Fact]
    public void ServicesFromAbroad_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(210.00m, Tax("reverse-charge-purchase", 1000.00m, SaleDate));
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Null(code.Parts.Single().ClaimableShare);
        Assert.Equal(1m, Rules.Part(code.Parts.Single().PartId)!.ClaimableShare);
    }

    // Art. 319 (20) m: the invoice carries the words "taxare inversa" when the customer owes the tax.
    [Fact]
    public void ReverseChargeSale_NoteOnTheInvoice()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Equal("taxare inversă", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // Art. 278 (2) puts a service to a business where the customer is established, art. 307 (2) and 331 (1) do not tell a non-EU customer apart, so no separate outside code is set.
    [Fact]
    public void NoSeparateCodeOutsideTheBloc()
    {
        Assert.Null(Rules.PlaceOfSupply.BusinessServicesOutsideBlocCode);
    }

    // Art. 322 (1): the tax period is the calendar month, and art. 322 (2) lets a business with turnover up to EUR 100,000 and no intra-EU acquisitions use the quarter.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("ro-anaf")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("RON", agency.Currency);
        Assert.Null(agency.Region);
    }

    // Art. 323 (1) and 326 (1): the return and the payment are due by the 25th of the month after the period.
    [Theory]
    [InlineData(2026, 12, 31, 2027, 1, 25)]
    [InlineData(2027, 1, 31, 2027, 2, 25)]
    [InlineData(2027, 5, 31, 2027, 6, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void DueDates_Monthly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    // Art. 323 (1): a quarterly period ends with its third month, so the return is due by the 25th of the next month.
    [Theory]
    [InlineData(2027, 3, 31, 2027, 4, 25)]
    [InlineData(2027, 6, 30, 2027, 7, 25)]
    [InlineData(2027, 9, 30, 2027, 10, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void DueDates_Quarterly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(py, pm, pd)));
    }

    // Every part is owed to the one tax authority.
    [Fact]
    public void AllPartsOwedToAnaf()
    {
        Assert.Single(Rules.Agencies);
        Assert.All(Rules.Parts, p => Assert.Equal("ro-anaf", p.AgencyId));
    }

    // Art. 282 (3): cash accounting (TVA la incasare) is optional, with a ceiling of RON 5,500,000 from 2027-01-01 that the file does not model; there is no flat scheme.
    [Fact]
    public void CashBasisAllowed_NoSimplifiedScheme()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", regular.Id);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
    }

    // Art. 310 (1): the small enterprise exemption applies up to annual turnover of RON 395,000, and art. 316 (1) b asks for registration once it is passed.
    [Fact]
    public void SmallBusinessThreshold_395000()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(395000m, threshold.Amount);
        Assert.Equal("RON", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("ro-anaf", threshold.AgencyId);
        Assert.Contains("395,000", threshold.Text);
    }

    // Art. 278 (2) and (3) and art. 294 (1) a: services to a business at the customer's place, services to a consumer at the supplier's, exports exempt.
    [Fact]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("zero", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
    }

    // Art. 275 (2) and 278 (5) h: a seller abroad owes Romanian tax on goods and on telecom and electronic services to consumers, and art. 307 (2) makes the business customer owe it on services.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule rule = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, rule.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, rule.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, rule.ServicesToBusinesses);
    }

    // Directive 98/6/EC art. 2 (a): the selling price to a consumer includes VAT.
    [Fact]
    public void PricesIncludeTax_EuMember()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("RON", Rules.Currency);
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
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
        Assert.Contains(Rules.Sources, s => s.Url.Contains("Cod_fiscal_norme_2023"));
        Assert.Contains(Rules.Sources, s => s.Url.Contains("tva_2025.pdf"));
        Assert.Contains(Rules.Sources, s => s.Url.Contains("CELEX:31998L0006"));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
