using System.Globalization;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class KrRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("KR");

    private static decimal Percent(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static TaxPartRule OnlyPart(string codeId)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"KR has no code {codeId}.");
        return Rules.Part(Assert.Single(code.Parts).PartId)!;
    }

    private static decimal TaxOn(string codeId, decimal amount, DateTime date) =>
        Round(amount * OnlyPart(codeId).PercentOn(date)!.Value / 100m);

    private static TaxCodeRule SalesCodeFor(string productKind) =>
        Rules.Codes.Single(c => c.ForSales && c.ProductKind == productKind);

    private static FilingMethodRule Simplified => Rules.FilingMethods.Single(m => m.Id == "simplified");

    private static SchemeRateRule? SimplifiedRow(string option, DateTime date) =>
        Simplified.Rates.Where(r => r.Option == option && r.From <= date).MaxBy(r => r.From);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("kr-nts")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact(DisplayName = "VAT Act art. 30: a sale of 100,000 won at 10% owes 10,000 to the National Tax Service")]
    public void StandardSale()
    {
        TaxCodeRule standard = Rules.Codes.Single(c => c.IsDefault && c.ForSales);

        Assert.Equal(TaxTreatment.Standard, standard.Treatment);
        Assert.Equal(10000.00m, TaxOn(standard.Id, 100000.00m, SaleDate));
        Assert.Equal("kr-nts", OnlyPart(standard.Id).AgencyId);
        Assert.Equal("KRW", Rules.Currency);
    }

    [Fact(DisplayName = "VAT Act art. 30 (Act No. 11873, in force 2013-07-01): 10% from 1 July 2013, none before the file's first rate")]
    public void StandardRateStart()
    {
        TaxPartRule part = Rules.Part("kr-vat")!;

        Assert.Null(part.PercentOn(new DateTime(2013, 6, 30)));
        Assert.Equal(10m, part.PercentOn(new DateTime(2013, 7, 1)));
        Assert.Equal(10m, part.PercentOn(new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "VAT Act art. 2(4) and 30: a price of 110,000 won with tax is 100,000 of sales and 10,000 of VAT")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        decimal rate = OnlyPart("vat-10").PercentOn(SaleDate)!.Value;
        decimal sales = Round(110000.00m / (1m + rate / 100m));

        Assert.Equal(100000.00m, sales);
        Assert.Equal(10000.00m, 110000.00m - sales);
    }

    [Fact(DisplayName = "VAT Act art. 8 and 53-2: one national tax with one agency, so a sale to another region uses the same code")]
    public void SaleToAnotherRegion_SameCodeAndAgency()
    {
        Assert.Single(Rules.Agencies);
        Assert.Null(Rules.Agencies[0].Region);
        Assert.All(Rules.Codes, c => Assert.Null(c.Region));
        Assert.All(Rules.Parts, p => Assert.Null(p.AgencyForHomeRegion));
        Assert.Null(Rules.PlaceOfSupply.Territories);
    }

    [Fact(DisplayName = "VAT Act art. 21: exports of goods are zero-rated")]
    public void Export_ZeroRated()
    {
        TaxCodeRule export = Rules.Code(Rules.PlaceOfSupply.ExportCode)!;

        Assert.Equal(TaxTreatment.ZeroRated, export.Treatment);
        Assert.Empty(export.Parts);
        Assert.False(export.ForPurchases);
    }

    [Fact(DisplayName = "VAT Act art. 22: services supplied overseas are zero-rated")]
    public void ServicesSuppliedOverseas_ZeroRated()
    {
        TaxCodeRule code = Rules.Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!)!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
    }

    [Fact(DisplayName = "VAT Act art. 21 to 24 and 26: general zero-rated and exempt codes carry no tax")]
    public void ZeroRatedAndExemptCodes()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Empty(Rules.Code("zero")!.Parts);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Empty(Rules.Code("exempt")!.Parts);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("none")!.Treatment);
    }

    [Theory(DisplayName = "VAT Act art. 26(1) 5, 6, 8, 11, 12, 14 with Decree art. 35, 36, 38, 40, 41: medical, education, books, newspapers, finance, insurance, housing rent and land are exempt")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = SalesCodeFor(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "VAT Act art. 26(1) 1: groceries are exempt only when unprocessed, so the kind has no code of its own")]
    public void Groceries_NoCode()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.ProductKind == "groceries");
    }

    [Fact(DisplayName = "VAT Act art. 39(1) 6 with Decree art. 79: VAT on business development expenses is not deductible")]
    public void Entertainment_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(10m, Rules.Part(part.PartId)!.PercentOn(SaleDate));
        Assert.Equal(0.00m, Round(1000.00m * part.ClaimableShare!.Value));
    }

    [Fact(DisplayName = "VAT Act art. 39(1) 5: VAT on buying and running passenger vehicles is not deductible")]
    public void Vehicles_NotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "vehicles");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(10m, Rules.Part(part.PartId)!.PercentOn(SaleDate));
    }

    [Fact(DisplayName = "VAT Act art. 38 and 39: meals, travel, fuel, phone and capital purchases are deductible in full, so they need no code of their own")]
    public void OtherPurchaseKinds_FullyClaimable()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.PurchaseKind is "meals" or "travel" or "fuel" or "phone" or "capital" or "gifts");
        Assert.All(Rules.Parts, p => Assert.Equal(1m, p.ClaimableShare));
    }

    [Fact(DisplayName = "VAT Act art. 52(1): a taxable business receiving services from abroad is excluded from payment by proxy, so there is no reverse charge")]
    public void NoReverseCharge()
    {
        Assert.Null(Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.DoesNotContain(Rules.Codes, c => c.Treatment == TaxTreatment.ReverseCharge);
        Assert.Equal(ForeignSellerRule.NotOwed, Rules.ForeignSellers!.ServicesToBusinesses);
    }

    [Fact(DisplayName = "VAT Act art. 53-2(1): foreign sellers of electronic services to consumers register and charge; their goods are taxed at import")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.DigitalOnly, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.NotOwed, foreign.GoodsToConsumers);
    }

    [Fact(DisplayName = "VAT Act art. 19 and 20: goods follow where they move from and services where they are supplied, a home sale 10%, an export zero-rated, services to a business abroad zero-rated")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Customer, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal("services-abroad-zero", place.BusinessServicesAbroadCode);
        Assert.Null(place.BusinessServicesOutsideBlocCode);
        Assert.Equal("vat-10", Rules.Codes.Single(c => c.IsDefault && c.ForSales).Id);
        Assert.Empty(place.Exceptions);
    }

    [Fact(DisplayName = "VAT Act art. 48(1): preliminary and final returns are due 25 days after the period ends")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("kr-nts")!;

        Assert.Equal(
            new[] { SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly, SalesTaxFrequency.HalfYearly }.OrderBy(f => f),
            agency.Frequencies.OrderBy(f => f));
        Assert.Equal(SalesTaxFrequency.HalfYearly, agency.DefaultFrequency);
        Assert.Equal(1, agency.DefaultYearStartMonth);
        Assert.Equal("KRW", agency.Currency);
    }

    [Fact(DisplayName = "VAT Act art. 49(1): the first-half return, 1 January to 30 June 2027, is due 25 July 2027; the second half is due 25 January 2028")]
    public void HalfYearlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 1, 25), Due(SalesTaxFrequency.HalfYearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 7, 25), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 25), Due(SalesTaxFrequency.HalfYearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "VAT Act art. 48(1) table: preliminary returns for 1 January to 31 March and 1 July to 30 September are due 25 April and 25 October")]
    public void QuarterlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 10, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2027, 7, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2028, 1, 25), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "VAT Act art. 5(1) 1 and 67(1): a simplified taxable person's year is 1 January to 31 December, due 25 January")]
    public void YearlyDueDates()
    {
        Assert.Equal(new DateTime(2027, 1, 25), Due(SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2028, 1, 25), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "VAT Act art. 15 to 17: tax is due when goods are delivered or services done, so there is no cash basis")]
    public void NoCashBasis()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.All(Rules.FilingMethods, m => Assert.False(m.CashBasisAllowed));
    }

    [Fact(DisplayName = "VAT Act art. 8(1): every entrepreneur registers within 20 days of starting, so the file has no registration threshold")]
    public void NoRegistrationThreshold()
    {
        Assert.Empty(Rules.Thresholds);
    }

    [Fact(DisplayName = "VAT Act art. 2(4) and 61, Decree art. 109(1): the simplified method is for sole proprietors with prior-year proceeds under 104,000,000 won, and it works on proceeds with tax")]
    public void SimplifiedMethod()
    {
        FilingMethodRule method = Simplified;

        Assert.Equal(FilingMethodKind.PercentOfSales, method.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, method.Base);
        Assert.False(method.IsDefault);
        Assert.False(method.ClaimsCapitalPurchases);
        Assert.False(method.ClaimsReverseCharge);
        Assert.Null(method.DominantShare);
        Assert.Null(method.DefaultSalesCode);
        Assert.Contains("104,000,000", method.Name);
        Assert.Contains("simplified", Rules.Agency("kr-nts")!.FilingMethods);
    }

    [Theory(DisplayName = "VAT Act art. 63(2) with Decree art. 111(2): proceeds of 1,000,000 won times the business type's value-added rate times 10%")]
    [InlineData("retail-food", "15000.00")]
    [InlineData("manufacturing-farming", "20000.00")]
    [InlineData("accommodation", "25000.00")]
    [InlineData("construction-transport-information", "30000.00")]
    [InlineData("finance-professional-property", "40000.00")]
    [InlineData("other-services", "30000.00")]
    public void SimplifiedTaxByBusinessType(string option, string tax)
    {
        SchemeRateRule row = SimplifiedRow(option, SaleDate)!;

        Assert.Equal(Percent(tax), Round(1000000.00m * row.Percent / 100m));
    }

    [Fact(DisplayName = "Decree art. 111(2), worked by hand: a restaurant's proceeds of 11,000,000 won owe 11,000,000 x 15% x 10% = 165,000")]
    public void SimplifiedCase_Restaurant()
    {
        SchemeRateRule row = SimplifiedRow("retail-food", new DateTime(2027, 6, 30))!;

        Assert.Equal(165000.00m, Round(11000000.00m * row.Percent / 100m));
    }

    [Fact(DisplayName = "Decree art. 111(2), worked by hand: a guesthouse's proceeds of 2,750,000 won owe 2,750,000 x 25% x 10% = 68,750")]
    public void SimplifiedCase_Accommodation()
    {
        SchemeRateRule row = SimplifiedRow("accommodation", new DateTime(2027, 12, 31))!;

        Assert.Equal(68750.00m, Round(2750000.00m * row.Percent / 100m));
    }

    [Fact(DisplayName = "VAT Act art. 63(2), worked by hand: a sale of 110,000 won holds 10,000 of VAT and a retailer owes 1,650 of it, keeping 8,350")]
    public void SimplifiedCase_TaxKept()
    {
        SchemeRateRule row = SimplifiedRow("retail-food", SaleDate)!;
        decimal included = 110000.00m;
        decimal tax = included - Round(included / (1m + OnlyPart("vat-10").PercentOn(SaleDate)!.Value / 100m));
        decimal owed = Round(included * row.Percent / 100m);

        Assert.Equal(10000.00m, tax);
        Assert.Equal(1650.00m, owed);
        Assert.Equal(8350.00m, tax - owed);
    }

    [Theory(DisplayName = "Decree art. 111(2) as in force for supplies from 1 July 2021 (Decree No. 31447 addenda art. 17): no row the day before, the table's row on the day")]
    [InlineData("2021-06-30", false)]
    [InlineData("2021-07-01", true)]
    public void SimplifiedRatesStart(string date, bool hasRow)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);

        Assert.Equal(hasRow, SimplifiedRow("retail-food", day) != null);
        Assert.Equal(hasRow, SimplifiedRow("finance-professional-property", day) != null);
    }

    [Fact(DisplayName = "Decree art. 111(2): every simplified row starts on 1 July 2021 and the business types are the six in the table")]
    public void SimplifiedRows()
    {
        Assert.Equal(6, Simplified.Rates.Count);
        Assert.All(Simplified.Rates, r => Assert.Equal(new DateTime(2021, 7, 1), r.From));
        Assert.All(Simplified.Rates, r => Assert.Null(r.PartId));
        Assert.Equal(6, Simplified.Rates.Select(r => r.Option).Distinct().Count());
    }

    [Fact(DisplayName = "VAT Act art. 63(3) and 69: the 0.5% purchase credit and the 48,000,000 won exemption are named in the method, since the shared shapes cannot work them out")]
    public void SimplifiedMethod_NamesWhatItLeavesOut()
    {
        Assert.Null(Simplified.CreditPercent);
        Assert.Contains("0.5%", Simplified.Name);
        Assert.Contains("48,000,000", Simplified.Name);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
    }
}
