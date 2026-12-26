using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class ThRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("TH");

    private static decimal Tax(decimal amount, DateTime date) =>
        Math.Round(amount * Rules.Part("th-vat")!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime Due(SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency("th-rd")!.Due.Single(d => d.Frequency == frequency);
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(rule.Months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.DayOfMonth => month.AddDays(Math.Min(rule.Day!.Value, monthEnd.Day) - 1),
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact(DisplayName = "Standard sale at 7% (RD VAT page 6043 section 4.1): 1,000.00 owes 70.00")]
    public void StandardSale()
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("th-vat", Assert.Single(code.Parts).PartId);
        Assert.Equal("th-rd", Rules.Part("th-vat")!.AgencyId);
        Assert.Equal(70.00m, Tax(1000.00m, new DateTime(2027, 2, 15)));
    }

    [Fact(DisplayName = "Standard sale by hand at 7%: 250.50 owes 17.535, rounded to 17.54")]
    public void StandardSale_RoundsHalfUp() => Assert.Equal(17.54m, Tax(250.50m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Standard sale by hand at 7%: 100.07 owes 7.0049, rounded to 7.00")]
    public void StandardSale_RoundsDown() => Assert.Equal(7.00m, Tax(100.07m, new DateTime(2027, 2, 15)));

    [Fact(DisplayName = "Standard code is the default sales code")]
    public void StandardIsDefault() => Assert.Equal("standard", Assert.Single(Rules.Codes, c => c.IsDefault).Id);

    [Fact(DisplayName = "Royal Decree 807 section 3: the 7% rate runs to 30 Sep 2027 and starts 1 Oct 2017")]
    public void RateDates()
    {
        TaxPartRule vat = Rules.Part("th-vat")!;

        Assert.Null(vat.PercentOn(new DateTime(2017, 9, 30)));
        Assert.Equal(7m, vat.PercentOn(new DateTime(2017, 10, 1)));
        Assert.Equal(7m, vat.PercentOn(new DateTime(2027, 9, 30)));
        Assert.Single(vat.Rates);
    }

    [Theory(DisplayName = "Revenue Code section 80/1: zero-rated and exempt codes carry no parts")]
    [InlineData("zero", TaxTreatment.ZeroRated)]
    [InlineData("export", TaxTreatment.ZeroRated)]
    [InlineData("exempt", TaxTreatment.Exempt)]
    [InlineData("none", TaxTreatment.OutOfScope)]
    public void UntaxedCodes(string id, TaxTreatment treatment)
    {
        TaxCodeRule code = Rules.Code(id)!;

        Assert.Equal(treatment, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Revenue Code section 80/1(1): the export code is for sales only")]
    public void ExportIsSalesOnly() => Assert.False(Rules.Code("export")!.ForPurchases);

    [Theory(DisplayName = "Revenue Code section 81(1): these product kinds are exempt")]
    [InlineData("newspapers")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("passengerTransport")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
    }

    [Fact(DisplayName = "Revenue Code section 82/5(4) and RD VAT page 6043 section 8: entertainment input tax is not claimable")]
    public void EntertainmentPurchase_NothingClaimable()
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("th-vat", part.PartId);
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Fact(DisplayName = "Ordinary purchase VAT is fully claimable (Revenue Code section 82/3)")]
    public void OrdinaryPurchase_FullyClaimable() => Assert.Equal(1m, Rules.Part("th-vat")!.ClaimableShare);

    [Fact(DisplayName = "RD VAT page 6043 section 10 and Revenue Code section 83/6: a Thai buyer of services from abroad reports VAT 36 and pays the tax")]
    public void ImportedServices_ReverseCharge()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;
        TaxCodeRule code = Rules.Code(place.ImportedServicesCode!)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal("th-vat", Assert.Single(code.Parts).PartId);
        Assert.False(code.ForSales);
        Assert.Equal(7.00m, Tax(100.00m, new DateTime(2027, 3, 1)));
    }

    [Fact(DisplayName = "Revenue Code section 80/1(1) and (2): exports and services used abroad are zero-rated, so goods follow the customer and services are taxed where the business supplies them")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.ExportCode)!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.BusinessServicesAbroadCode ?? place.ExportCode)!.Treatment);
    }

    [Fact(DisplayName = "Revenue Code section 80/1(1): goods sold to a consumer abroad take the zero-rated export code")]
    public void PlaceOfSupply_ExportOfGoodsToConsumer()
    {
        TaxChoice choice = SalesTaxTestRules.SaleTo("TH", "United States", new DateTime(2027, 2, 15));

        Assert.Equal("TH:export", choice.CodeId);
    }

    [Fact(DisplayName = "Revenue Code sections 82/13 and 83/6: foreign services used in Thailand owe Thai VAT, and a business buyer remits it")]
    public void ForeignSellers()
    {
        ForeignSellerRule foreign = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, foreign.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, foreign.ServicesToBusinesses);
        Assert.Equal(ForeignSellerRule.NotOwed, foreign.GoodsToConsumers);
    }

    [Theory(DisplayName = "Revenue Code section 83: a return is due by the 15th of the following month")]
    [InlineData(2027, 1, 31, 2027, 2, 15)]
    [InlineData(2027, 2, 28, 2027, 3, 15)]
    [InlineData(2027, 6, 30, 2027, 7, 15)]
    [InlineData(2027, 12, 31, 2028, 1, 15)]
    public void MonthlyDue(int py, int pm, int pd, int dy, int dm, int dd) =>
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));

    [Fact(DisplayName = "Revenue Code section 83: the tax period is a calendar month, so only monthly returns exist")]
    public void OnlyMonthly()
    {
        TaxAgencyRule agency = Rules.Agency("th-rd")!;

        Assert.Equal([SalesTaxFrequency.Monthly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal("THB", agency.Currency);
    }

    [Fact(DisplayName = "RD VAT page 6043 section 1: register above THB 1,800,000 of annual turnover")]
    public void Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(1_800_000m, threshold.Amount);
        Assert.Equal("THB", threshold.Currency);
        Assert.Equal("th-rd", threshold.AgencyId);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.False(string.IsNullOrWhiteSpace(threshold.Text));
    }

    [Fact(DisplayName = "Revenue Code section 83: VAT is on the accruals basis, with only the regular method and no cash basis")]
    public void NoSchemesNoCashBasis()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Rules file is valid and lists sources")]
    public void Valid()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
        Assert.NotEmpty(Rules.Sources);
        Assert.Equal("THB", Rules.Currency);
        Assert.Null(Rules.MemberOf);
    }
}
