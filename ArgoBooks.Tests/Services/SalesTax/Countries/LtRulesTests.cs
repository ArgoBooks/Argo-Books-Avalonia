using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class LtRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("LT");

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"LT has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static TaxCodeRule ProductCode(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule PurchaseCode(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("lt-vmi")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        return month.AddDays(Math.Min(rule.Day!.Value, DateTime.DaysInMonth(month.Year, month.Month)) - 1);
    }

    // PVM law Art. 2(32) and Art. 19(1): the standard rate is 21%.
    [Fact]
    public void StandardSale_21Percent_Art19_1()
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

    // PVM law Art. 19(3) from 2026-01-01 (Law XV-287) and VMI "Lengvatinis 12 proc. PVM tarifas": 12% on accommodation, regular passenger transport and art and culture.
    [Theory]
    [InlineData("accommodation")]
    [InlineData("passengerTransport")]
    public void TwelvePercentKinds_Art19_3(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(12.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    [Fact]
    public void CultureCode_12Percent_Art19_3_3()
    {
        TaxCodeRule code = Rules.Code("culture-12")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(12.00m, Tax("culture-12", 100.00m, SaleDate));
        Assert.Equal(24.00m, Tax("culture-12", 200.00m, SaleDate));
    }

    // Art. 19(3) in the 2025-06-28 edition set 9% and VMI says "nuo 2015-01-01 iki 2025-12-31 taikomas lengvatinis 9 proc.": 9% to 2025-12-31, 12% from 2026-01-01.
    [Theory]
    [InlineData(2025, 12, 31, "9.00")]
    [InlineData(2026, 1, 1, "12.00")]
    [InlineData(2027, 2, 15, "12.00")]
    public void AccommodationRate_ChangeOn1January2026(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(ProductCode("accommodation").Id, 100.00m, new DateTime(year, month, day)));
    }

    // Art. 19(3) point 2 (2025-06-28 edition) put books at 9%, and Art. 19(4) point 4 from 2026-01-01 puts them at 5%.
    [Theory]
    [InlineData(2025, 12, 31, "9.00")]
    [InlineData(2026, 1, 1, "5.00")]
    [InlineData(2027, 2, 15, "5.00")]
    public void BookRate_ChangeOn1January2026(int year, int month, int day, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), Tax(ProductCode("books").Id, 100.00m, new DateTime(year, month, day)));
    }

    // Art. 19(4): 5% on medicines and medical aids (reimbursed or prescription), and on periodicals; books from 2026-01-01.
    [Theory]
    [InlineData("medicine")]
    [InlineData("medicalDevices")]
    [InlineData("newspapers")]
    [InlineData("books")]
    public void FivePercentKinds_Art19_4(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(5.00m, Tax(code.Id, 100.00m, SaleDate));
    }

    // By hand: 49.90 x 12% = 5.988, so 5.99; 49.90 x 5% = 2.495, so 2.50.
    [Fact]
    public void ReducedRates_RoundToTheCent()
    {
        Assert.Equal(5.99m, Tax(ProductCode("accommodation").Id, 49.90m, SaleDate));
        Assert.Equal(2.50m, Tax(ProductCode("newspapers").Id, 49.90m, SaleDate));
    }

    // The name carries the rate, so the change on 2026-01-01 needs no new code.
    [Fact]
    public void ReducedNames_ShowTheRate()
    {
        Assert.Contains("{rate}", ProductCode("accommodation").Name);
        Assert.Contains("{rate}", ProductCode("books").Name);
    }

    // Art. 71(2): a business under the small business scheme charges no VAT; Art. 80(1) point 13 asks for a reference to the provision.
    [Fact]
    public void SmallBusinessCode_ExemptWithNote()
    {
        TaxCodeRule code = Rules.Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Contains("71 str. 2 d.", code.InvoiceNote);
    }

    // Art. 20 health care, 22 education, 27 insurance, 28 finance, 31(1) residential rent, 32(2) land: no VAT charged, no input tax claim.
    [Theory]
    [InlineData("healthcare", "20 str.")]
    [InlineData("education", "22 str.")]
    [InlineData("insurance", "27 str.")]
    [InlineData("financialServices", "28 str.")]
    [InlineData("residentialRent", "31 str.")]
    [InlineData("land", "32 str.")]
    public void ExemptKinds_Art20To32(string kind, string article)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.Equal(0m, Tax(code.Id, 100.00m, SaleDate));
        Assert.Contains(article, code.InvoiceNote);
    }

    // Art. 62(2) point 3: no input tax on passenger cars up to 8 seats unless resold, rented out or used for paid passenger transport.
    [Fact]
    public void CarPurchase_NothingClaimable()
    {
        TaxCodeRule code = PurchaseCode("vehicles");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal("lt-vat-standard", part.PartId);
        Assert.False(code.ForSales);
    }

    // Art. 62(2) point 1: half the input tax on representation costs. By hand: 200 x 21% = 42.00, half is 21.00.
    [Theory]
    [InlineData("meals")]
    [InlineData("entertainment")]
    public void RepresentationPurchases_HalfClaimable(string kind)
    {
        TaxCodeRule code = PurchaseCode(kind);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0.5m, part.ClaimableShare);
        Assert.Equal(42.00m, Tax(code.Id, 200.00m, SaleDate));
        Assert.Equal(21.00m, Tax(code.Id, 200.00m, SaleDate) * part.ClaimableShare!.Value);
        Assert.False(code.ForSales);
    }

    // Art. 57 and 58: ordinary purchases keep the whole input tax.
    [Fact]
    public void OrdinaryPurchase_FullyClaimable()
    {
        Assert.Equal(1m, Rules.Part("lt-vat-standard")!.ClaimableShare);
        Assert.True(Rules.Code("standard")!.ForPurchases);
    }

    // Art. 95(2): the buyer of services from a business abroad owes the tax, and Art. 95(6) lets the buyer claim it back. By hand: 1,000 x 21% = 210.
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

    // Art. 80(1) point 17: the invoice carries the words "Atvirkštinis apmokestinimas".
    [Fact]
    public void ReverseChargeSale_NoteOnTheInvoice()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-sale")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Equal("Atvirkštinis apmokestinimas", code.InvoiceNote);
        Assert.Equal("reverse-charge-sale", Rules.PlaceOfSupply.BusinessServicesAbroadCode);
    }

    // Art. 96(1) point 3: a VAT payer who orders construction work withholds and pays the VAT, so the purchase code is not only for foreign suppliers.
    [Fact]
    public void ReverseChargeNameCoversConstructionWork()
    {
        Assert.Contains("construction", Rules.Code("reverse-charge-purchase")!.Name);
    }

    // Art. 85(1): a monthly return is due by the 25th of the next month.
    [Theory]
    [InlineData(2027, 1, 31, 2027, 2, 25)]
    [InlineData(2027, 5, 31, 2027, 6, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void DueDates_Monthly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    // Art. 85(1-1): a quarterly return is due by the 25th of the first month of the next quarter.
    [Theory]
    [InlineData(2027, 3, 31, 2027, 4, 25)]
    [InlineData(2027, 6, 30, 2027, 7, 25)]
    [InlineData(2027, 9, 30, 2027, 10, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void DueDates_Quarterly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(py, pm, pd)));
    }

    // Art. 85(2): a half-yearly return is due by the 25th of the first month of the next half-year.
    [Theory]
    [InlineData(2027, 6, 30, 2027, 7, 25)]
    [InlineData(2027, 12, 31, 2028, 1, 25)]
    public void DueDates_HalfYearly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.HalfYearly, new DateTime(py, pm, pd)));
    }

    // Art. 84: a month, a quarter on request when income was at most EUR 300,000, and a half-year for a natural person.
    [Fact]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("lt-vmi")!;

        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("EUR", agency.Currency);
        Assert.Null(agency.Region);
    }

    [Fact]
    public void AllPartsOwedToTheTaxInspectorate()
    {
        Assert.Single(Rules.Agencies);
        Assert.All(Rules.Parts, p => Assert.Equal("lt-vmi", p.AgencyId));
    }

    // Art. 14(1): the tax point is the invoice, and only farmers selling produce may use payment (Art. 14(9)), so cash basis is not offered.
    [Fact]
    public void NoCashBasis_NoSimplifiedScheme()
    {
        FilingMethodRule regular = Assert.Single(Rules.FilingMethods);

        Assert.Equal("regular", regular.Id);
        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.False(regular.CashBasisAllowed);
    }

    // Art. 71(2): EUR 45,000 in the previous calendar year.
    [Fact]
    public void SmallBusinessThreshold_45000()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(45000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Equal("lt-vmi", threshold.AgencyId);
        Assert.Contains("45,000", threshold.Text);
    }

    // Art. 13(2): services to a business at the customer's seat, to others at the supplier's; Art. 41 and 0% (Art. 19(5)) for exports.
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

    // Art. 71(1), 13(15) and 95(2): a seller abroad registers for goods, a consumer buys digital services at the consumer's place, and a business customer owes the tax on services.
    [Fact]
    public void ForeignSellers()
    {
        ForeignSellerRule rule = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, rule.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, rule.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, rule.ServicesToBusinesses);
    }

    // Consumer Rights Protection Law Art. 2(7): the sale price includes VAT.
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
        Assert.Contains(Rules.Sources, s => s.Url.Contains("TAIS.163423"));
        Assert.Contains(Rules.Sources, s => s.Url.StartsWith("https://www.vmi.lt/"));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
