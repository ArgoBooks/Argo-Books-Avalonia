using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.India;

/// <summary>
/// The sample company's own India settings: Deshmukh Home Furnishings, a sole proprietor in Maharashtra
/// with ₹2,40,00,000 of turnover in 2025-26, GSTIN 27AKXPD4821M1ZM, filing monthly.
/// </summary>
public class IndiaCompanyTests
{
    private static CompanyInfo Deshmukh(string? businessType = CompanyInfo.SoleProprietorship, decimal? turnover = 2_40_00_000m, bool profession = false) => new()
    {
        Country = "India",
        ProvinceState = "MH",
        BusinessType = businessType,
        India = new CompanyIndia { Pan = "AKXPD4821M", Tan = "PNED12345F", TurnoverLastYear = turnover, IsProfession = profession, UpiId = "deshmukhhome@hdfcbank" }
    };

    [Theory(DisplayName = "Notification 78/2020-CT: an HSN code needs 4 digits up to ₹5 crore of turnover last year and 6 above it")]
    [InlineData(2_40_00_000, 4)]
    [InlineData(5_00_00_000, 4)]
    [InlineData(5_00_00_001, 6)]
    public void HsnDigits_FollowTurnover(decimal turnover, int digits)
    {
        Assert.Equal(digits, IndiaCompany.HsnDigits(Deshmukh(turnover: turnover)));
    }

    [Fact(DisplayName = "A company that hasn't entered its turnover needs 4-digit HSN codes")]
    public void HsnDigits_NoTurnover()
    {
        Assert.Equal(4, IndiaCompany.HsnDigits(new CompanyInfo { Country = "India" }));
    }

    [Theory(DisplayName = "Notification 10/2023-CT: invoices to businesses go through the e-invoice portal above ₹5 crore of turnover")]
    [InlineData(2_40_00_000, false)]
    [InlineData(5_00_00_000, false)]
    [InlineData(5_00_00_001, true)]
    public void EInvoiceLine(decimal turnover, bool over)
    {
        Assert.Equal(over, IndiaCompany.OverEInvoiceLine(turnover));
        Assert.False(IndiaCompany.OverEInvoiceLine(null));
    }

    [Fact(DisplayName = "The company's GSTIN comes from its GST registration, in capitals without spaces")]
    public void Gstin_FromRegistration()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "India";
        Assert.Null(IndiaCompany.Gstin(data));

        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "r", Country = "IN", AgencyId = "in-gst", IsHome = true, Number = "27akxpd4821m1zm " });

        Assert.True(IndiaCompany.Is(data));
        Assert.Equal("27AKXPD4821M1ZM", IndiaCompany.Gstin(data));
    }

    [Fact(DisplayName = "A LUT covers exports in the financial year it was filed for, April to March")]
    public void Lut_CoversItsFinancialYear()
    {
        var registration = new TaxRegistration
        {
            India = new GstRegistrationDetails { Luts = [new GstLut { Year = 2026, Arn = "AD270326012345X" }] }
        };

        Assert.Equal("AD270326012345X", IndiaCompany.LutFor(registration, new DateTime(2026, 4, 1)));
        Assert.Equal("AD270326012345X", IndiaCompany.LutFor(registration, new DateTime(2027, 3, 31)));
        Assert.Null(IndiaCompany.LutFor(registration, new DateTime(2027, 4, 1)));
        Assert.Null(IndiaCompany.LutFor(new TaxRegistration(), new DateTime(2026, 6, 1)));
    }

    [Theory(DisplayName = "Income-tax Act 2025: an individual or HUF deducts TDS above ₹1 crore of business turnover or ₹50 lakh of professional receipts; a firm or company always does")]
    [InlineData(CompanyInfo.SoleProprietorship, 2_40_00_000, false, true)]
    [InlineData(CompanyInfo.SoleProprietorship, 80_00_000, false, false)]
    [InlineData(CompanyInfo.SoleProprietorship, 1_00_00_000, false, false)]
    [InlineData(CompanyInfo.SoleProprietorship, 60_00_000, true, true)]
    [InlineData(CompanyInfo.HinduUndividedFamily, 40_00_000, true, false)]
    [InlineData(CompanyInfo.Llp, 10_00_000, false, true)]
    [InlineData(CompanyInfo.LimitedCompany, 0, false, true)]
    public void Tds_MustDeduct(string businessType, decimal turnover, bool profession, bool deducts)
    {
        Assert.Equal(deducts, IndiaTds.MustDeduct(Deshmukh(businessType, turnover, profession)));
    }

    [Theory(DisplayName = "TDS rates: contract work 1% to a person, 2% to a firm; professional fees 10%; technical services and commission 2%")]
    [InlineData(TdsPayment.ContractWork, "AWZPS7711K", 1)]
    [InlineData(TdsPayment.ContractWork, "AAFFJ6610B", 2)]
    [InlineData(TdsPayment.ProfessionalFees, "AAFFJ6610B", 10)]
    [InlineData(TdsPayment.TechnicalServices, "AAFFJ6610B", 2)]
    [InlineData(TdsPayment.Commission, "AWZPS7711K", 2)]
    [InlineData(TdsPayment.RentOfProperty, "ALQPB3306H", 10)]
    [InlineData(TdsPayment.RentOfMachinery, "ALQPB3306H", 2)]
    [InlineData(TdsPayment.BuyingGoods, "AAFFJ6610B", 0.1)]
    public void Tds_Rates(TdsPayment payment, string pan, double rate)
    {
        Assert.Equal((decimal)rate, IndiaTds.RateFor(payment, pan));
        Assert.Equal(20m, IndiaTds.NoPanRate);
    }

    [Fact(DisplayName = "Every GST rate a product can carry has its CGST + SGST and IGST sale codes in the India rules")]
    public void GstRates_HaveCodes()
    {
        SalesTaxRules rules = SalesTaxTestRules.Load("IN");

        foreach (decimal rate in IndiaGstRates.Rates)
        {
            var ids = IndiaGstRates.SaleCodeIds(new ProductIndia { GstRate = rate })!;
            Assert.All(ids, id => Assert.NotNull(rules.Code(id)));
        }

        Assert.Contains(IndiaGstRates.StandardRate, IndiaGstRates.Rates);
        Assert.Equal(new[] { "cgst-sgst-18", "igst-18" }, IndiaGstRates.SaleCodeIds(new ProductIndia { GstRate = 18m }));
        Assert.Equal(new[] { "cgst-sgst-0.25", "igst-0.25" }, IndiaGstRates.SaleCodeIds(new ProductIndia { GstRate = 0.25m }));
        Assert.Equal(new[] { "nil-rated" }, IndiaGstRates.SaleCodeIds(new ProductIndia { GstRate = 0m }));
        Assert.Equal(new[] { "exempt" }, IndiaGstRates.SaleCodeIds(new ProductIndia { GstRate = 18m, IsExempt = true }));
        Assert.Null(IndiaGstRates.SaleCodeIds(new ProductIndia()));
        Assert.Null(IndiaGstRates.SaleCodeIds(null));
    }

    [Fact(DisplayName = "CGST Rule 49: a nil-rated sale goes on a bill of supply with no tax, like an exempt one")]
    public void NilRated_BillOfSupply()
    {
        TaxCodeRule nil = SalesTaxTestRules.Load("IN").Code("nil-rated")!;

        Assert.Equal(TaxTreatment.Exempt, nil.Treatment);
        Assert.Equal("billOfSupply", nil.DocumentKind);
        Assert.Empty(nil.Parts);
    }
}
