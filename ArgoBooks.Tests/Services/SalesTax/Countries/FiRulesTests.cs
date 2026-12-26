using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class FiRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("FI");

    private static decimal Tax(string codeId, decimal amount, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"FI has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, "fi-vero", periodEnd, frequency);

    [Fact(DisplayName = "Standard sale: 25.5% of 19,310.00 is 4,924.05 (vero.fi when-to-file-and-pay, tax on domestic sales example)")]
    public void StandardSale()
    {
        Assert.Equal(4924.05m, Tax("standard", 19310.00m, SaleDate));
        Assert.Equal("fi-vero", Rules.Part("fi-vat")!.AgencyId);
    }

    [Fact(DisplayName = "Standard rate is 25.5% from 1 Sept 2024 (vero.fi rates-of-vat, overview of changes)")]
    public void StandardRateStart()
    {
        Assert.Equal(25.5m, Rules.Part("fi-vat")!.PercentOn(new DateTime(2024, 9, 1)));
    }

    [Fact(DisplayName = "Standard rate is 24% from 1 Jan 2013 until 31 Aug 2024 (Finlex law 706/2012, 84 §)")]
    public void StandardRateBefore25Point5()
    {
        TaxPartRule vat = Rules.Part("fi-vat")!;

        Assert.Equal(24m, vat.PercentOn(new DateTime(2013, 1, 1)));
        Assert.Equal(24m, vat.PercentOn(new DateTime(2024, 8, 31)));
    }

    [Fact(DisplayName = "Reduced 14% to 13.5% on 1 Jan 2026: day before and day of (vero.fi rates-of-vat)")]
    public void ReducedRateChange()
    {
        TaxPartRule reduced = Rules.Part("fi-vat-reduced")!;

        Assert.Equal(14m, reduced.PercentOn(new DateTime(2025, 12, 31)));
        Assert.Equal(13.5m, reduced.PercentOn(new DateTime(2026, 1, 1)));
        Assert.Equal(14m, reduced.PercentOn(new DateTime(2025, 1, 1)));
    }

    [Fact(DisplayName = "Groceries at 13.5%: 60.00 of groceries carries 8.10 (vero.fi rates-of-vat, pickup example)")]
    public void GroceriesSale()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "groceries");

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(8.10m, Tax(code.Id, 60.00m, SaleDate));
    }

    [Theory(DisplayName = "Reduced 13.5% product kinds (vero.fi rates-of-vat, reduced rate list)")]
    [InlineData("restaurantMeals")]
    [InlineData("books")]
    [InlineData("medicine")]
    [InlineData("passengerTransport")]
    [InlineData("accommodation")]
    public void ReducedKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(27.00m, Tax(code.Id, 200.00m, SaleDate));
    }

    [Fact(DisplayName = "Newspapers at 10%: 200.00 carries 20.00 (vero.fi rates-of-vat, third rate)")]
    public void NewspapersTenPercent()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == "newspapers");

        Assert.Equal(20.00m, Tax(code.Id, 200.00m, SaleDate));
    }

    [Theory(DisplayName = "Exempt kinds: healthcare, financial and insurance (vero.fi rates-of-vat, exempt operations)")]
    [InlineData("healthcare")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "Zero-rated: exports outside the EU and sales to EU businesses (vero.fi rates-of-vat, 0% list)")]
    public void ZeroRated()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.Empty(Rules.Code("export")!.Parts);
    }

    [Fact(DisplayName = "Entertainment purchases: none of the VAT is claimable (vero.fi deducting-vat-on-purchases)")]
    public void EntertainmentNotClaimable()
    {
        TaxCodeRule code = Rules.Codes.Single(c => c.PurchaseKind == "entertainment");

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(0m, part.ClaimableShare);
    }

    [Fact(DisplayName = "Services from abroad: 10,000.00 at 25.5% is 2,550.00 reverse charge (vero.fi when-to-file-and-pay, services from other EU states example)")]
    public void ReverseChargeServicesFromAbroad()
    {
        string id = Rules.PlaceOfSupply.ImportedServicesCode!;

        Assert.Equal(TaxTreatment.ReverseCharge, Rules.Code(id)!.Treatment);
        Assert.Equal(2550.00m, Tax(id, 10000.00m, SaleDate));
    }

    [Fact(DisplayName = "Goods bought from other EU countries: 18,000.00 at 25.5% is 4,590.00 (vero.fi when-to-file-and-pay, intra-Community acquisitions example)")]
    public void EuGoodsAcquisition()
    {
        TaxCodeRule code = Rules.Code("eu-acquisition")!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Equal(4590.00m, Tax("eu-acquisition", 18000.00m, SaleDate));
    }

    [Fact(DisplayName = "Construction services bought: buyer pays 25.5%; seller invoices without VAT (vero.fi reverse charge in the construction sector)")]
    public void ConstructionReverseCharge()
    {
        TaxCodeRule purchase = Rules.Code("construction-purchase")!;
        TaxCodeRule sale = Rules.Code("construction-sale")!;

        Assert.Equal(TaxTreatment.ReverseCharge, purchase.Treatment);
        Assert.Equal(255.00m, Tax("construction-purchase", 1000.00m, SaleDate));
        Assert.Empty(sale.Parts);
        Assert.Contains("reverse charge", sale.InvoiceNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "Place of supply: goods by customer, services to businesses where the buyer is (vero.fi when-to-file-and-pay, sales of services to other EU states)")]
    public void PlaceOfSupply()
    {
        PlaceOfSupplyRule place = Rules.PlaceOfSupply;

        Assert.Equal(PlaceOfSupplyRule.Customer, place.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, place.Services);
        Assert.Equal("export", place.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code(place.BusinessServicesAbroadCode!)!.Treatment);
        Assert.Contains("reverse charge", Rules.Code(place.BusinessServicesAbroadCode!)!.InvoiceNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "Foreign sellers: consumers owe local VAT, businesses reverse charge (vero.fi VAT for foreign businesses in Finland)")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Registration threshold is EUR 20,000 a calendar year (vero.fi how-to-register-for-vat)")]
    public void RegistrationThreshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(20000m, threshold.Amount);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
    }

    [Fact(DisplayName = "Monthly returns are due on the 12th of the second month after: March is 12 May (vero.fi when-to-file-and-pay, due dates)")]
    public void MonthlyDue()
    {
        Assert.Equal(new DateTime(2027, 5, 12), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 3, 12), Due(SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
    }

    [Fact(DisplayName = "Quarterly due dates 12 May, 12 August, 12 November, 12 February (vero.fi when-to-file-and-pay, due dates)")]
    public void QuarterlyDue()
    {
        Assert.Equal(new DateTime(2027, 5, 12), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 8, 12), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 6, 30)));
        Assert.Equal(new DateTime(2027, 11, 12), Due(SalesTaxFrequency.Quarterly, new DateTime(2027, 9, 30)));
        Assert.Equal(new DateTime(2027, 2, 12), Due(SalesTaxFrequency.Quarterly, new DateTime(2026, 12, 31)));
    }

    [Fact(DisplayName = "Yearly returns are due at the end of February (vero.fi when-to-file-and-pay, due dates)")]
    public void YearlyDue()
    {
        Assert.Equal(new DateTime(2028, 2, 29), Due(SalesTaxFrequency.Yearly, new DateTime(2027, 12, 31)));
    }

    [Fact(DisplayName = "Frequencies are month, quarter and year; month is the default (vero.fi tax period)")]
    public void Frequencies()
    {
        TaxAgencyRule agency = Rules.Agency("fi-vero")!;

        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(new[] { SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly }, agency.Frequencies);
    }

    [Fact(DisplayName = "No simplified scheme, and cash basis is open up to EUR 500,000 of turnover (vero.fi pienyrityksen maksuperusteinen alv)")]
    public void CashBasisUpTo500000()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.True(method.CashBasisAllowed);
        Assert.Contains(Rules.Thresholds, t => t.Amount == 500000m && t.Currency == "EUR");
        Assert.Equal(20000m, Rules.Thresholds[0].Amount);
    }

    [Fact(DisplayName = "Consumer prices include VAT and the country is an EU member (KKV price information)")]
    public void PricesAndMembership()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "vero.fi business operations exempt from VAT: education and the rental of real estate and apartments are exempt")]
    [InlineData("education")]
    [InlineData("residentialRent")]
    public void ExemptKinds_HaveAnExemptCode(string kind)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.ProductKind == kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "VAT Directive art. 45: a Canadian consultant's service to a Finnish consumer is supplied in Canada, so Finnish VAT is not charged even with a Finnish registration")]
    public void CanadianConsultant_ServiceToAFinnishConsumer_IsAnExport()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "Ontario", ["ca-cra", Rules.Agencies[0].Id], "Finland", null, null, new DateTime(2027, 3, 15), true, null, "FI");

        Assert.Equal("CA:export", choice.CodeId);
        Assert.False(choice.Unregistered);
    }
}
