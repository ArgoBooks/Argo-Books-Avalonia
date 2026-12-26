using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class CaRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("CA");

    private static List<(string PartId, string AgencyId, decimal Amount)> Parts(string codeId, decimal amount, string homeRegion)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"CA has no code {codeId}.");
        return code.Parts.Select(p =>
        {
            TaxPartRule part = Rules.Part(p.PartId)!;
            string agency = part.AgencyForHomeRegion?.GetValueOrDefault(homeRegion) ?? part.AgencyId;
            decimal tax = Math.Round(amount * part.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero);
            return (part.Id, agency, tax);
        }).ToList();
    }

    private static DateTime Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd, string? businessType = null)
    {
        DueRule rule = Rules.Agency(agencyId)!.Due.Single(d => d.Frequency == frequency);
        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == periodEnd.Month
            && (e.BusinessTypes == null || (businessType != null && e.BusinessTypes.Contains(businessType))));
        int months = exception?.Months ?? rule.Months;
        int? day = exception?.Day ?? rule.Day;
        var month = new DateTime(periodEnd.Year, periodEnd.Month, 1).AddMonths(months);
        DateTime monthEnd = month.AddMonths(1).AddDays(-1);
        return rule.Rule switch
        {
            DueRule.EndOfMonth => monthEnd.AddDays(rule.Days ?? 0),
            DueRule.DayOfMonth => month.AddDays(Math.Min(day!.Value, monthEnd.Day) - 1),
            _ => periodEnd.AddDays(rule.Days ?? 0),
        };
    }

    [Fact]
    public void HstOntarioSale()
    {
        var parts = Parts("hst-on", 100.00m, "ON");

        var part = Assert.Single(parts);
        Assert.Equal(("ca-hst-on", "ca-cra", 13.00m), part);
    }

    [Fact]
    public void QuebecSale()
    {
        var parts = Parts("gst-qst", 100.00m, "QC");

        Assert.Equal(2, parts.Count);
        Assert.Equal(5.00m, parts.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(9.98m, parts.Single(p => p.PartId == "ca-qst").Amount);
    }

    [Fact]
    public void BritishColumbiaSale()
    {
        var parts = Parts("gst-pst-bc", 100.00m, "BC");

        Assert.Equal(2, parts.Count);
        Assert.Equal(("ca-gst", "ca-cra", 5.00m), parts.Single(p => p.PartId == "ca-gst"));
        Assert.Equal(("ca-pst-bc", "ca-bc", 7.00m), parts.Single(p => p.PartId == "ca-pst-bc"));
    }

    [Fact]
    public void BcPurchase_ClaimsGstOnly()
    {
        TaxCodeRule code = Rules.Code("gst-pst-bc")!;

        decimal Share(string partId) =>
            code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

        Assert.Equal(1m, Share("ca-gst"));
        Assert.Equal(0m, Share("ca-pst-bc"));
    }

    [Fact]
    public void OntarioMeals_HalfClaimable()
    {
        TaxCodeRule code = Rules.Code("meals-hst-on")!;

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("ca-hst-on", part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
    }

    [Fact]
    public void BcMeals_GstOnlyHalfClaimable()
    {
        TaxCodeRule code = Rules.Codes.Where(c => c.PurchaseKind == "meals" && c.Region is "BC" or null)
            .OrderBy(c => c.Region == null).First();

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("ca-gst", part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
    }

    [Fact]
    public void QuebecBusiness_OwesGstAndQstToRevenuQuebec()
    {
        var parts = Parts("gst-qst", 100.00m, "QC");

        Assert.All(parts, p => Assert.Equal("ca-rq", p.AgencyId));
    }

    [Fact]
    public void QuebecQuickMethod_RatePerPart()
    {
        var services = Rules.FilingMethods.Single(m => m.Id == "quick").Rates.Where(r => r.Option == "services" && r.Region == "QC").ToList();

        Assert.Equal(3.6m, services.Single(r => r.PartId == "ca-gst").Percent);
        SchemeRateRule qst = services.Single(r => r.PartId == "ca-qst");
        Assert.Equal(6.6m, qst.Percent);
        Assert.Equal(31421m, qst.CreditLimit);
    }

    [Fact]
    public void QuickMethodRates()
    {
        FilingMethodRule quick = Rules.FilingMethods.Single(m => m.Id == "quick");

        Assert.Equal(FilingMethodKind.PercentOfSales, quick.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, quick.Base);
        Assert.Equal(8.8m, quick.Rates.Single(r => r.Option == "services" && r.Region == "ON" && r.PartId == "ca-hst-on").Percent);
        Assert.Equal(3.6m, quick.Rates.Single(r => r.Option == "services" && r.Region == "AB" && r.PartId == "ca-gst").Percent);
        Assert.Equal(1m, quick.CreditPercent);
        Assert.Equal(30000m, quick.CreditLimit);
        Assert.True(quick.ClaimsCapitalPurchases);
    }

    [Theory]
    [InlineData("ON", "services", "ca-gst", "1.8")]
    [InlineData("ON", "goods", "ca-hst-on", "4.4")]
    [InlineData("BC", "services", "ca-hst-on", "10.5")]
    [InlineData("BC", "goods", "ca-hst-on", "8.8")]
    [InlineData("BC", "goods", "ca-gst", "1.8")]
    [InlineData("QC", "services", "ca-hst-on", "10.5")]
    [InlineData("QC", "goods", "ca-hst-on", "8.8")]
    public void QuickMethodRate_BySalePart(string region, string option, string partId, string percent)
    {
        SchemeRateRule rate = Rules.FilingMethods.Single(m => m.Id == "quick").Rates
            .Single(r => r.Region == region && r.Option == option && r.PartId == partId);

        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), rate.Percent);
    }

    [Fact]
    public void QuickMethod_OntarioGoodsOnGstOnlySales_ZeroWithCredit()
    {
        SchemeRateRule rate = Rules.FilingMethods.Single(m => m.Id == "quick").Rates
            .Single(r => r.Region == "ON" && r.Option == "goods" && r.PartId == "ca-gst");

        Assert.Equal(0m, rate.Percent);
        Assert.Equal(2.8m, rate.UncappedCreditPercent);
    }

    [Fact]
    public void DueDates_SoleProprietorPaysByApril30()
    {
        var yearEnd = new DateTime(2026, 12, 31);

        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-cra", SalesTaxFrequency.Yearly, yearEnd, CompanyInfo.SoleProprietorship));
        Assert.Equal(new DateTime(2027, 3, 31), Due("ca-cra", SalesTaxFrequency.Yearly, yearEnd, "Corporation"));
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-rq", SalesTaxFrequency.Yearly, yearEnd, CompanyInfo.SoleProprietorship));
        Assert.Equal(new DateTime(2027, 3, 31), Due("ca-rq", SalesTaxFrequency.Yearly, yearEnd, "Corporation"));
    }

    [Fact]
    public void DueDates_RevenuQuebec()
    {
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-rq", SalesTaxFrequency.Yearly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-rq", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-cra", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due("ca-cra", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 31), Due("ca-cra", SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-bc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
    }

    // CRA GST/HST calculator (and rates), rates by province: NS 14%, NB, NL and PE 15%.
    [Theory]
    [InlineData("hst-ns", "NS", "ca-hst-ns", "14.00")]
    [InlineData("hst-nb", "NB", "ca-hst-nb", "15.00")]
    [InlineData("hst-nl", "NL", "ca-hst-nl", "15.00")]
    [InlineData("hst-pe", "PE", "ca-hst-pe", "15.00")]
    public void HstProvinceSale(string codeId, string region, string partId, string tax)
    {
        var part = Assert.Single(Parts(codeId, 100.00m, region));

        Assert.Equal((partId, "ca-cra", decimal.Parse(tax, CultureInfo.InvariantCulture)), part);
        Assert.Equal(region, Rules.Code(codeId)!.Region);
    }

    // CRA calculator: SK GST 5% and PST 6%; SK PST-5 p. 1: the GST is excluded in calculating the PST.
    [Fact]
    public void SaskatchewanSale()
    {
        var parts = Parts("gst-pst-sk", 100.00m, "SK");

        Assert.Equal(2, parts.Count);
        Assert.Equal(("ca-gst", "ca-cra", 5.00m), parts.Single(p => p.PartId == "ca-gst"));
        Assert.Equal(("ca-pst-sk", "ca-sk", 6.00m), parts.Single(p => p.PartId == "ca-pst-sk"));
    }

    // MB RST 004 PDF p. 1: RST is 7% on the price before GST; its bad-debt example (PDF p. 3) charges $150 plus $7.50 GST and $10.50 RST.
    [Fact]
    public void ManitobaSale_Bulletin004Example()
    {
        var parts = Parts("gst-rst-mb", 150.00m, "MB");

        Assert.Equal(2, parts.Count);
        Assert.Equal(("ca-gst", "ca-cra", 7.50m), parts.Single(p => p.PartId == "ca-gst"));
        Assert.Equal(("ca-rst-mb", "ca-mb", 10.50m), parts.Single(p => p.PartId == "ca-rst-mb"));
    }

    // CRA calculator: AB, NT, NU and YT charge GST 5% and no provincial tax.
    [Theory]
    [InlineData("Alberta", "AB")]
    [InlineData("Yukon", "YT")]
    [InlineData("Northwest Territories", "NT")]
    [InlineData("Nunavut", "NU")]
    public void GstOnlyTerritorySale_UsesGst(string province, string region)
    {
        CompanyData data = Company(province, Registration("ca-cra"));
        string customer = AddCustomer(data, "Canada", province);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("CA:gst", choice.CodeId);
        Assert.Equal(region, choice.Place.Region);
        Assert.Equal(("ca-gst", "ca-cra", 5.00m), Assert.Single(Parts("gst", 100.00m, region)));
    }

    [Theory]
    [InlineData("NS", "hst-ns")]
    [InlineData("NB", "hst-nb")]
    [InlineData("NL", "hst-nl")]
    [InlineData("PE", "hst-pe")]
    [InlineData("SK", "gst-pst-sk")]
    [InlineData("MB", "gst-rst-mb")]
    [InlineData("ON", "hst-on")]
    [InlineData("QC", "gst-qst")]
    [InlineData("BC", "gst-pst-bc")]
    public void EachProvince_HasOneDefaultSalesCode(string region, string codeId)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault && c.ForSales && c.Region == region && c.Supply == null);

        Assert.Equal(codeId, code.Id);
    }

    // BC Small business guide to PST, "PST rates": PST is on goods, software, legal and telecommunication services and services to goods, and design and consulting are exempt, so other services take GST alone.
    [Fact]
    public void BcServices_TakeGstAlone_AndSoftwareAndTelecomKeepPst()
    {
        TaxCodeRule services = Assert.Single(Rules.Codes, c => c.IsDefault && c.Region == "BC" && c.Supply == TaxCodeRule.Services);
        TaxCodeRule digital = Assert.Single(Rules.Codes, c => c.Region == "BC" && c.ProductKind == "digitalServices");

        Assert.Equal("gst-bc-services", services.Id);
        Assert.Equal(["ca-gst"], services.Parts.Select(p => p.PartId));
        Assert.Equal(["ca-gst", "ca-pst-bc"], digital.Parts.Select(p => p.PartId));
    }

    // RC4058 (Forms and publications) and IN-203-V p. 12: Revenu Québec administers the GST/HST for businesses located in Quebec.
    [Theory]
    [InlineData("hst-ns")]
    [InlineData("hst-nb")]
    [InlineData("hst-nl")]
    [InlineData("hst-pe")]
    public void QuebecBusiness_OwesHstToRevenuQuebec(string codeId)
    {
        Assert.All(Parts(codeId, 100.00m, "QC"), p => Assert.Equal("ca-rq", p.AgencyId));
    }

    [Fact]
    public void ProvincialAgencies()
    {
        TaxAgencyRule sk = Rules.Agency("ca-sk")!;
        TaxAgencyRule mb = Rules.Agency("ca-mb")!;

        Assert.Equal("SK", sk.Region);
        Assert.Equal("MB", mb.Region);
        Assert.Equal("CAD", sk.Currency);
        Assert.Equal("CAD", mb.Currency);
        // SK PST-5 p. 10 and MB RST 004 PDF p. 2: monthly, quarterly or annual returns.
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], sk.Frequencies);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], mb.Frequencies);
    }

    // A record that charged only the provincial tax fits a code with that part alone.
    [Theory]
    [InlineData("pst-bc", "BC", "ca-pst-bc", "ca-bc", "7.00")]
    [InlineData("pst-sk", "SK", "ca-pst-sk", "ca-sk", "6.00")]
    [InlineData("rst-mb", "MB", "ca-rst-mb", "ca-mb", "7.00")]
    [InlineData("qst", "QC", "ca-qst", "ca-rq", "9.98")]
    public void ProvincialTaxAloneCodes(string codeId, string region, string partId, string agencyId, string tax)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(region, code.Region);
        Assert.False(code.IsDefault);
        Assert.Equal((partId, agencyId, decimal.Parse(tax, CultureInfo.InvariantCulture)), Assert.Single(Parts(codeId, 100.00m, region)));
    }

    // SK PST and MB RST are retail taxes on the business's own use, with no credit for tax paid on its purchases.
    [Theory]
    [InlineData("gst-pst-sk", "ca-pst-sk")]
    [InlineData("gst-rst-mb", "ca-rst-mb")]
    public void PrairiePurchase_ClaimsGstOnly(string codeId, string provincialPart)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        decimal Share(string partId) =>
            code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;

        Assert.Equal(1m, Share("ca-gst"));
        Assert.Equal(0m, Share(provincialPart));
    }

    // RC4022: 50% of the GST/HST on meals and entertainment is claimable.
    [Theory]
    [InlineData("meals-hst-ns", "NS", "ca-hst-ns", "meals")]
    [InlineData("entertainment-hst-ns", "NS", "ca-hst-ns", "entertainment")]
    [InlineData("meals-hst-nb", "NB", "ca-hst-nb", "meals")]
    [InlineData("entertainment-hst-nb", "NB", "ca-hst-nb", "entertainment")]
    [InlineData("meals-hst-nl", "NL", "ca-hst-nl", "meals")]
    [InlineData("entertainment-hst-nl", "NL", "ca-hst-nl", "entertainment")]
    [InlineData("meals-hst-pe", "PE", "ca-hst-pe", "meals")]
    [InlineData("entertainment-hst-pe", "PE", "ca-hst-pe", "entertainment")]
    public void HstProvinceMealsAndEntertainment_HalfClaimable(string codeId, string region, string partId, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(region, code.Region);
        Assert.Equal(kind, code.PurchaseKind);
        Assert.False(code.ForSales);
        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(partId, part.PartId);
        Assert.Equal(0.5m, part.ClaimableShare);
    }

    // SK PST-33 p. 2: restaurant meals bear PST since April 1, 2017; MB RST 030 printed p. 5: food sold in restaurants is taxable.
    // A $100 meal: GST 5.00 of which half, 2.50, is claimable (RC4022), and PST 6.00 or RST 7.00, none claimable.
    [Theory]
    [InlineData("SK", "ca-pst-sk", "6.00")]
    [InlineData("MB", "ca-rst-mb", "7.00")]
    public void PrairieMeals_GstHalfClaimable_ProvincialTaxNone(string region, string provincialPart, string provincialTax)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.PurchaseKind == "meals" && c.Region == region);
        var parts = Parts(code.Id, 100.00m, region);

        decimal Share(string partId) =>
            code.Parts.Single(p => p.PartId == partId).ClaimableShare ?? Rules.Part(partId)!.ClaimableShare;
        decimal claimable = parts.Sum(p => Math.Round(p.Amount * Share(p.PartId), 2, MidpointRounding.AwayFromZero));

        Assert.Equal(5.00m, parts.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(decimal.Parse(provincialTax, CultureInfo.InvariantCulture), parts.Single(p => p.PartId == provincialPart).Amount);
        Assert.Equal(2.50m, claimable);
    }

    // RC4022: basic groceries are zero-rated; exports are zero-rated.
    [Fact]
    public void ZeroRatedAndExemptCodes_HaveNoParts()
    {
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("groceries")!.Treatment);
        Assert.Equal("groceries", Rules.Code("groceries")!.ProductKind);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.All(new[] { "zero", "exempt", "groceries", "export" }, id => Assert.Empty(Rules.Code(id)!.Parts));
    }

    // CRA calculator and RC4022: Nova Scotia's HST went from 15% to 14% on April 1, 2025.
    [Fact]
    public void NovaScotiaRateChange_DayBeforeAndDayOf()
    {
        TaxPartRule part = Rules.Part("ca-hst-ns")!;

        Assert.Equal(15m, part.PercentOn(new DateTime(2025, 3, 31)));
        Assert.Equal(14m, part.PercentOn(new DateTime(2025, 4, 1)));
    }

    [Fact]
    public void NovaScotiaRateChange_CodeNameFollowsTheRate()
    {
        CompanyData data = Company("Nova Scotia", Registration("ca-cra"));
        var catalog = new TaxCodeCatalog(data, SalesTaxTestRules.Service("CA"));

        Assert.Equal("HST 15% (NS)", catalog.Resolve("CA:hst-ns", new DateTime(2025, 3, 31))!.Name);
        Assert.Equal("HST 14% (NS)", catalog.Resolve("CA:hst-ns", new DateTime(2025, 4, 1))!.Name);
    }

    // CRA calculator table of rates since April 1, 2013, and GI-191 for the July 1, 2016 increases in NB and NL.
    [Theory]
    [InlineData("ca-hst-nb", "2016-06-30", "13")]
    [InlineData("ca-hst-nb", "2016-07-01", "15")]
    [InlineData("ca-hst-nl", "2016-06-30", "13")]
    [InlineData("ca-hst-nl", "2016-07-01", "15")]
    [InlineData("ca-hst-pe", "2016-09-30", "14")]
    [InlineData("ca-hst-pe", "2016-10-01", "15")]
    [InlineData("ca-hst-ns", "2013-04-01", "15")]
    public void HstRateHistory(string partId, string date, string percent)
    {
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture),
            Rules.Part(partId)!.PercentOn(DateTime.Parse(date, CultureInfo.InvariantCulture)));
    }

    // SK 2017-18 Budget revenue backgrounder: PST from 5% to 6% effective March 23, 2017. MB Notice RST 19-01: 8% to 7% effective July 1, 2019.
    [Fact]
    public void PrairieRateStartDates()
    {
        Assert.Null(Rules.Part("ca-pst-sk")!.PercentOn(new DateTime(2017, 3, 22)));
        Assert.Equal(6m, Rules.Part("ca-pst-sk")!.PercentOn(new DateTime(2017, 3, 23)));
        Assert.Null(Rules.Part("ca-rst-mb")!.PercentOn(new DateTime(2019, 6, 30)));
        Assert.Equal(7m, Rules.Part("ca-rst-mb")!.PercentOn(new DateTime(2019, 7, 1)));
    }

    // RC4058 remittance rate charts, by the column the Applicable rates table gives the business's province.
    [Theory]
    [InlineData("NS", "goods", "ca-hst-ns", "2025-04-01", "4.7")]
    [InlineData("NS", "goods", "ca-hst-ns", "2025-03-31", "5.0")]
    [InlineData("NS", "services", "ca-hst-ns", "2025-04-01", "9.4")]
    [InlineData("NS", "services", "ca-hst-ns", "2025-03-31", "10.0")]
    [InlineData("NS", "services", "ca-gst", "2027-02-15", "1.6")]
    [InlineData("NS", "services", "ca-gst", "2025-03-31", "1.4")]
    [InlineData("NS", "goods", "ca-hst-on", "2027-02-15", "3.9")]
    [InlineData("NS", "services", "ca-hst-nb", "2027-02-15", "10.2")]
    [InlineData("NB", "goods", "ca-hst-nb", "2027-02-15", "5.0")]
    [InlineData("NB", "services", "ca-hst-nb", "2027-02-15", "10.0")]
    [InlineData("NB", "goods", "ca-hst-on", "2027-02-15", "3.3")]
    [InlineData("NB", "services", "ca-gst", "2027-02-15", "1.4")]
    [InlineData("NB", "goods", "ca-hst-ns", "2027-02-15", "4.2")]
    [InlineData("NB", "services", "ca-hst-ns", "2027-02-15", "9.2")]
    [InlineData("NL", "services", "ca-hst-nl", "2027-02-15", "10.0")]
    [InlineData("PE", "goods", "ca-hst-pe", "2027-02-15", "5.0")]
    [InlineData("ON", "goods", "ca-hst-ns", "2027-02-15", "5.3")]
    [InlineData("ON", "services", "ca-hst-ns", "2025-03-31", "10.4")]
    [InlineData("ON", "services", "ca-hst-pe", "2027-02-15", "10.4")]
    [InlineData("AB", "goods", "ca-hst-ns", "2027-02-15", "9.6")]
    [InlineData("AB", "goods", "ca-hst-ns", "2025-03-31", "10.4")]
    [InlineData("SK", "services", "ca-hst-ns", "2027-02-15", "11.3")]
    [InlineData("MB", "services", "ca-hst-nb", "2027-02-15", "12.0")]
    [InlineData("YT", "goods", "ca-hst-nl", "2027-02-15", "10.4")]
    [InlineData("QC", "services", "ca-hst-pe", "2027-02-15", "12.0")]
    [InlineData("QC", "goods", "ca-hst-ns", "2027-02-15", "9.6")]
    public void QuickMethodRate_HstProvinces(string region, string option, string partId, string date, string percent)
    {
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), QuickRow(region, option, partId, date).Percent);
    }

    // RC4058 goods chart, sales where GST at 5% applies: 0% and a 4.0% credit in column 4, 0% and 3.4% in column 3.
    [Theory]
    [InlineData("NB", "2027-02-15", "4.0")]
    [InlineData("NL", "2027-02-15", "4.0")]
    [InlineData("PE", "2027-02-15", "4.0")]
    [InlineData("NS", "2025-03-31", "4.0")]
    [InlineData("NS", "2025-04-01", "3.4")]
    public void QuickMethod_AtlanticGoodsOnGstOnlySales_ZeroWithCredit(string region, string date, string credit)
    {
        SchemeRateRule rate = QuickRow(region, "goods", "ca-gst", date);

        Assert.Equal(0m, rate.Percent);
        Assert.Equal(decimal.Parse(credit, CultureInfo.InvariantCulture), rate.UncappedCreditPercent);
    }

    // Every business's province has a row for sales of each GST/HST part, so no Quick Method sale falls back to the regular method.
    [Fact]
    public void QuickMethod_EveryProvinceHasEveryGstHstPart()
    {
        string[] regions = ["AB", "BC", "MB", "NB", "NL", "NS", "NT", "NU", "ON", "PE", "QC", "SK", "YT"];
        string[] parts = ["ca-gst", "ca-hst-on", "ca-hst-ns", "ca-hst-nb", "ca-hst-nl", "ca-hst-pe"];

        foreach (string region in regions)
        {
            foreach (string option in new[] { "goods", "services" })
            {
                foreach (string part in parts)
                {
                    Assert.NotNull(QuickRow(region, option, part, "2027-02-15"));
                }
            }
        }
    }

    // RC4058 example, Al and Bob's Lumber Yard (Hamilton, ON, goods), first quarter of 2025: 1,584 - 252 - 300 = 1,032.
    [Fact]
    public void QuickMethod_Rc4058LumberYardExample()
    {
        TaxRegistration cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "goods");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "ON", "CAD", cra);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        SalesTaxSchemesTests.Sale(data, rules, "CA:gst", 9000.00m, new DateTime(2025, 2, 10), "CAD", includesTax: true);
        SalesTaxSchemesTests.Sale(data, rules, "CA:hst-on", 36000.00m, new DateTime(2025, 2, 20), "CAD", includesTax: true);

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1Of(2025), rules: rules);

        Assert.Equal(1584.00m, amounts.Scheme!.Remittance);
        Assert.Equal(552.00m, amounts.Scheme.Credit);
        Assert.Equal(1032.00m, amounts.Owed);
    }

    // By hand from RC4058: an NS services business sells 10,000.00 + 14% HST (1,400.00) in Q1 2027; 11,400 x 9.4% = 1,071.60, less 1% of 11,400 = 114.00, owes 957.60.
    [Fact]
    public void QuickMethod_NovaScotiaServicesAfterTheRateChange_ByHand()
    {
        TaxRegistration cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "NS", "CAD", cra);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        SalesTaxSchemesTests.Sale(data, rules, "CA:hst-ns", 10000.00m, new DateTime(2027, 2, 15), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1Of(2027), rules: rules);

        Assert.Equal(1071.60m, amounts.Scheme!.Remittance);
        Assert.Equal(114.00m, amounts.Scheme.Credit);
        Assert.Equal(957.60m, amounts.Owed);
    }

    // By hand from RC4058: the same business in Q1 2025, before the change, sells 10,000.00 + 15% HST (1,500.00); 11,500 x 10.0% = 1,150.00, less 115.00, owes 1,035.00.
    [Fact]
    public void QuickMethod_NovaScotiaServicesBeforeTheRateChange_ByHand()
    {
        TaxRegistration cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "NS", "CAD", cra);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        SalesTaxSchemesTests.Sale(data, rules, "CA:hst-ns", 10000.00m, new DateTime(2025, 2, 15), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1Of(2025), rules: rules);

        Assert.Equal(1150.00m, amounts.Scheme!.Remittance);
        Assert.Equal(115.00m, amounts.Scheme.Credit);
        Assert.Equal(1035.00m, amounts.Owed);
    }

    // By hand from RC4058: an NB goods business sells 10,000.00 + 5% GST to Alberta in Q1 2027; 0% remittance, 4.0% credit of 420.00 and 1% of 105.00, so 525.00 comes back.
    [Fact]
    public void QuickMethod_NewBrunswickGoodsSoldWithGstOnly_ByHand()
    {
        TaxRegistration cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "goods");
        CompanyData data = SalesTaxSchemesTests.Company("Canada", "NB", "CAD", cra);
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        SalesTaxSchemesTests.Sale(data, rules, "CA:gst", 10000.00m, new DateTime(2027, 2, 15), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1Of(2027), rules: rules);

        Assert.Equal(0m, amounts.Scheme!.Remittance);
        Assert.Equal(525.00m, amounts.Scheme.Credit);
        Assert.Equal(-525.00m, amounts.Owed);
    }

    // SK PST-5 p. 12: returns filed and paid electronically are due the last day of the month after the period; November 2024 is due December 31, 2024.
    [Fact]
    public void DueDates_Saskatchewan()
    {
        Assert.Equal(new DateTime(2024, 12, 31), SalesTaxDueDates.For(Rules, "ca-sk", new DateTime(2024, 11, 30), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(Rules, "ca-sk", new DateTime(2027, 3, 31), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 30), SalesTaxDueDates.For(Rules, "ca-sk", new DateTime(2027, 3, 31), SalesTaxFrequency.Quarterly));
        Assert.Equal(new DateTime(2028, 1, 31), SalesTaxDueDates.For(Rules, "ca-sk", new DateTime(2027, 12, 31), SalesTaxFrequency.Yearly));
    }

    // MB RST 004 PDF p. 7: due the 20th of the month after the period; February by March 20, January to March by April 20, the calendar year by January 20.
    [Fact]
    public void DueDates_Manitoba()
    {
        Assert.Equal(new DateTime(2026, 3, 20), SalesTaxDueDates.For(Rules, "ca-mb", new DateTime(2026, 2, 28), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 5, 20), SalesTaxDueDates.For(Rules, "ca-mb", new DateTime(2027, 4, 30), SalesTaxFrequency.Monthly));
        Assert.Equal(new DateTime(2027, 4, 20), SalesTaxDueDates.For(Rules, "ca-mb", new DateTime(2027, 3, 31), SalesTaxFrequency.Quarterly));
        Assert.Equal(new DateTime(2027, 1, 20), SalesTaxDueDates.For(Rules, "ca-mb", new DateTime(2026, 12, 31), SalesTaxFrequency.Yearly));
    }

    // CRA reporting deadlines apply to the HST provinces too: quarterly one month after, annual three months after.
    [Fact]
    public void DueDates_HstProvinceBusinessFilesWithCra()
    {
        CompanyData data = Company("Nova Scotia", Registration("ca-cra"));
        TaxRegistration reg = data.Settings.Company.SalesTaxRegistrations[0];
        reg.Frequency = SalesTaxFrequency.Quarterly;

        Assert.Equal(new DateTime(2027, 7, 31), SalesTaxDueDates.For(reg, new DateTime(2027, 6, 30), SalesTaxTestRules.Service("CA")));
    }

    // SK PST-5 pp. 2 and 5: a business outside Saskatchewan making retail sales there is licensed, and the $10,000 small trader guideline does not apply to it.
    // MB RST 004 PDF p. 4: an out-of-province business that has not paid Manitoba RST on the goods it resells there cannot use the $30,000 exception.
    [Theory]
    [InlineData("ca-sk", "SK", "0")]
    [InlineData("ca-mb", "MB", "0")]
    [InlineData("ca-cra", null, "30000")]
    [InlineData("ca-rq", "QC", "30000")]
    [InlineData("ca-bc", "BC", "10000")]
    public void Thresholds(string agencyId, string? region, string amount)
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == agencyId);

        Assert.Equal(region, threshold.Region);
        Assert.Equal(decimal.Parse(amount, CultureInfo.InvariantCulture), threshold.Amount);
        Assert.Equal("CAD", threshold.Currency);
        Assert.False(string.IsNullOrWhiteSpace(threshold.Text));
    }

    // RC4022 place of supply: a sale is taxed where the customer is, at that province's rate, and an export is zero-rated.
    [Fact]
    public void PlaceOfSupply_NovaScotiaBusiness()
    {
        CompanyData data = Company("Nova Scotia", Registration("ca-cra"));
        string home = AddCustomer(data, "Canada", "Nova Scotia");
        string ontario = AddCustomer(data, "Canada", "Ontario");
        string saskatchewan = AddCustomer(data, "Canada", "Saskatchewan");
        string usConsumer = AddCustomer(data, "United States", "Texas");
        string usBusiness = AddCustomer(data, "United States", "Texas", "12-3456789");
        TaxCodeChooser chooser = Chooser(data);

        TaxChoice atHome = chooser.ForSale(new SaleContext(SaleDate, home, null, false));
        Assert.Equal("CA:hst-ns", atHome.CodeId);
        Assert.Equal("ca-cra", atHome.OwedToAgencyId);
        Assert.Equal("CA:hst-on", chooser.ForSale(new SaleContext(SaleDate, ontario, null, false)).CodeId);
        Assert.Equal("CA:gst", chooser.ForSale(new SaleContext(SaleDate, saskatchewan, null, false)).CodeId);
        Assert.Equal("CA:export", chooser.ForSale(new SaleContext(SaleDate, usConsumer, null, false)).CodeId);
        Assert.Equal("CA:export", chooser.ForSale(new SaleContext(SaleDate, usConsumer, null, true)).CodeId);
        Assert.Equal("CA:export", chooser.ForSale(new SaleContext(SaleDate, usBusiness, null, true)).CodeId);
    }

    [Fact]
    public void PlaceOfSupply_RegisteredForProvincialTax_ChargesIt()
    {
        CompanyData data = Company("Manitoba", Registration("ca-cra"), Registration("ca-mb"));
        string manitoba = AddCustomer(data, "Canada", "Manitoba");
        string saskatchewan = AddCustomer(data, "Canada", "Saskatchewan");
        TaxCodeChooser chooser = Chooser(data);

        TaxChoice atHome = chooser.ForSale(new SaleContext(SaleDate, manitoba, null, false));

        Assert.Equal("CA:gst-rst-mb", atHome.CodeId);
        Assert.Equal("CA:gst", chooser.ForSale(new SaleContext(SaleDate, saskatchewan, null, false)).CodeId);
    }

    [Fact]
    public void Purchase_SaskatchewanMeals_GetsTheSaskatchewanMealsCode()
    {
        CompanyData data = Company("Saskatchewan", Registration("ca-cra"));
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "Canada", State = "Saskatchewan" } };
        data.Suppliers.Add(supplier);
        data.Categories.Add(new Category { Id = "cat-1", Name = "Meals", Type = CategoryType.Expense, PurchaseKind = "meals" });

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, "cat-1", false));

        Assert.Equal("CA:meals-gst-pst-sk", choice.CodeId);
    }

    private static SchemeRateRule QuickRow(string region, string option, string partId, string date)
    {
        DateTime day = DateTime.Parse(date, CultureInfo.InvariantCulture);
        return Rules.FilingMethods.Single(m => m.Id == "quick").Rates
            .Where(r => r.Region == region && r.Option == option && r.PartId == partId && r.From <= day)
            .MaxBy(r => r.From) ?? throw new InvalidOperationException($"No Quick Method row for {region} {option} {partId} on {date}.");
    }

    private static SalesTaxPeriods.Period Q1Of(int year) => new(new DateTime(year, 1, 1), new DateTime(year, 3, 31), new DateTime(year, 4, 30));

    private static TaxRegistration Registration(string agencyId) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = "CA", AgencyId = agencyId, IsHome = true };

    private static CompanyData Company(string province, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = "CAD";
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

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("CA");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }

    // RC4022 "Zero-rated supplies" and "Exempt supplies": prescription drugs and certain medical devices are zero-rated; health, education, financial, insurance and long-term residential rent are exempt.
    [Theory]
    [InlineData("medicine", "CA:medicine")]
    [InlineData("medicalDevices", "CA:medical-devices")]
    [InlineData("healthcare", "CA:healthcare")]
    [InlineData("education", "CA:education")]
    [InlineData("financialServices", "CA:financial-services")]
    [InlineData("insurance", "CA:insurance")]
    [InlineData("residentialRent", "CA:residential-rent")]
    public void OntarioSale_OfAnExemptOrZeroRatedKind_ChargesNoHst(string kind, string codeId)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "Ontario", ["ca-cra"], "Canada", "Ontario", kind, SaleDate);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Empty(Rules.Code(codeId[3..])!.Parts);
    }

    // RC4022 "Point-of-sale rebates": books in NB, NL, NS, ON and PE, children's clothing in NS, ON and PE, and qualifying newspapers in ON carry only the 5% federal part.
    [Theory]
    [InlineData("Ontario", "books", "CA:books-gst")]
    [InlineData("New Brunswick", "books", "CA:books-gst")]
    [InlineData("Nova Scotia", "childrensClothing", "CA:childrens-clothing-gst-ns")]
    [InlineData("Ontario", "childrensClothing", "CA:childrens-clothing-gst-on")]
    [InlineData("Prince Edward Island", "childrensClothing", "CA:childrens-clothing-gst-pe")]
    [InlineData("Ontario", "newspapers", "CA:newspapers-gst-on")]
    public void HstProvinceSale_OfARebatedKind_ChargesTheFederalPartOnly(string province, string kind, string codeId)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", province, ["ca-cra"], "Canada", province, kind, SaleDate);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(["ca-gst"], Rules.Code(codeId[3..])!.Parts.Select(p => p.PartId));
        Assert.Equal(5m, SalesTaxTestRules.PercentOf(Rules, codeId[3..], SaleDate));
    }

    // RC4022 lists no children's clothing rebate in New Brunswick, so it keeps the full 15% HST.
    [Fact]
    public void NewBrunswickSale_OfChildrensClothing_ChargesFullHst()
    {
        Assert.Equal("CA:hst-nb", SalesTaxTestRules.KindSale("CA", "New Brunswick", ["ca-cra"], "Canada", "New Brunswick", "childrensClothing", SaleDate).CodeId);
    }

    // BC small business guide (books, newspapers, children's clothing and food for human consumption, restaurant meals included, sold without PST); MB RST 030 (books, children's clothing at $150 or less); SK 2017-18 budget backgrounder (reading materials stay exempt).
    [Theory]
    [InlineData("British Columbia", "ca-bc", "books", "CA:books-gst")]
    [InlineData("British Columbia", "ca-bc", "newspapers", "CA:newspapers-gst-bc")]
    [InlineData("British Columbia", "ca-bc", "childrensClothing", "CA:childrens-clothing-gst-bc")]
    [InlineData("British Columbia", "ca-bc", "restaurantMeals", "CA:restaurant-meals-gst-bc")]
    [InlineData("Manitoba", "ca-mb", "books", "CA:books-gst")]
    [InlineData("Manitoba", "ca-mb", "childrensClothing", "CA:childrens-clothing-gst-mb")]
    [InlineData("Saskatchewan", "ca-sk", "books", "CA:books-gst")]
    [InlineData("Saskatchewan", "ca-sk", "newspapers", "CA:newspapers-gst-sk")]
    public void PstProvinceSale_OfAPstExemptKind_ChargesGstOnly(string province, string pstAgency, string kind, string codeId)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", province, ["ca-cra", pstAgency], "Canada", province, kind, SaleDate);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(["ca-gst"], Rules.Code(codeId[3..])!.Parts.Select(p => p.PartId));
    }

    // SK 2017-18 budget backgrounder: children's clothing became taxable on April 1, 2017; MB RST 030 exempts only free newspapers.
    [Theory]
    [InlineData("Saskatchewan", "ca-sk", "childrensClothing", "CA:gst-pst-sk")]
    [InlineData("Manitoba", "ca-mb", "newspapers", "CA:gst-rst-mb")]
    public void PstProvinceSale_OfATaxableKind_KeepsGstAndPst(string province, string pstAgency, string kind, string codeId)
    {
        Assert.Equal(codeId, SalesTaxTestRules.KindSale("CA", province, ["ca-cra", pstAgency], "Canada", province, kind, SaleDate).CodeId);
    }

    // IN-203-V (2026-03), zero-rated supplies: printed books with an ISBN are zero-rated for QST only, so a Quebec business charges GST alone and owes it to Revenu Québec.
    [Fact]
    public void QuebecSale_OfBooks_ChargesGstOnly()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "Quebec", ["ca-rq"], "Canada", "Quebec", "books", SaleDate);

        Assert.Equal("CA:books-gst", choice.CodeId);
        Assert.Equal("ca-rq", choice.OwedToAgencyId);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    // MB RST 030 Section 4: RST is not payable on a service the Act does not list, and general advice or consulting is exempt, so a consultant charges GST alone.
    [Fact]
    public void ManitobaConsultingService_TakesGstOnly_AndGoodsKeepRst()
    {
        TaxChoice service = SalesTaxTestRules.KindSale("CA", "Manitoba", ["ca-cra", "ca-mb"], "Canada", "Manitoba", null, SaleDate, isService: true);
        TaxChoice goods = SalesTaxTestRules.KindSale("CA", "Manitoba", ["ca-cra", "ca-mb"], "Canada", "Manitoba", null, SaleDate);

        Assert.Equal("CA:gst-mb-services", service.CodeId);
        Assert.Equal("ca-cra", service.OwedToAgencyId);
        Assert.Equal(5m, SalesTaxTestRules.PercentOf(Rules, "gst-mb-services", SaleDate));
        Assert.Equal("CA:gst-rst-mb", goods.CodeId);
    }

    // SK PST-46 Sections C and F: services not on the taxable list carry no PST, and management consulting is a non-taxable service.
    [Fact]
    public void SaskatchewanConsultingService_TakesGstOnly_AndGoodsKeepPst()
    {
        TaxChoice service = SalesTaxTestRules.KindSale("CA", "Saskatchewan", ["ca-cra", "ca-sk"], "Canada", "Saskatchewan", null, SaleDate, isService: true);
        TaxChoice goods = SalesTaxTestRules.KindSale("CA", "Saskatchewan", ["ca-cra", "ca-sk"], "Canada", "Saskatchewan", null, SaleDate);

        Assert.Equal("CA:gst-sk-services", service.CodeId);
        Assert.Equal(5m, SalesTaxTestRules.PercentOf(Rules, "gst-sk-services", SaleDate));
        Assert.Equal("CA:gst-pst-sk", goods.CodeId);
    }

    [Theory]
    [InlineData("MB")]
    [InlineData("SK")]
    [InlineData("BC")]
    public void PstProvince_HasOneServicesDefault_WithGstAlone(string region)
    {
        TaxCodeRule code = Assert.Single(Rules.Codes, c => c.IsDefault && c.ForSales && c.Region == region && c.Supply == TaxCodeRule.Services);

        Assert.Equal(["ca-gst"], code.Parts.Select(p => p.PartId));
    }

    // MB RST 030 Section 4 lists legal, accounting, engineering and repair services as taxable at 7%; SK PST-46 Section I lists them at 6%; BC PST 106 and PST 301 tax legal services and services to goods at 7%.
    [Theory]
    [InlineData("gst-rst-mb-services", "MB", "ca-rst-mb", "ca-mb", "7.00", "12")]
    [InlineData("gst-pst-sk-services", "SK", "ca-pst-sk", "ca-sk", "6.00", "11")]
    [InlineData("gst-pst-bc-legal-repairs", "BC", "ca-pst-bc", "ca-bc", "7.00", "12")]
    public void TaxableServicesCode_IsPickedByTheOwner_AndKeepsProvincialTax(string codeId, string region, string partId, string agencyId, string tax, string percent)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        var parts = Parts(codeId, 100.00m, region);

        Assert.Equal(region, code.Region);
        Assert.False(code.IsDefault);
        Assert.Null(code.ProductKind);
        Assert.Equal(("ca-gst", "ca-cra", 5.00m), parts.Single(p => p.PartId == "ca-gst"));
        Assert.Equal((partId, agencyId, decimal.Parse(tax, CultureInfo.InvariantCulture)), parts.Single(p => p.PartId == partId));
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, codeId, SaleDate));
    }

    // MB RST 030 Section 4 (short-term accommodation, telecommunications, cloud computing and streaming); SK PST-47 (lodging under 30 days), PST-7 (software and computer services) and PST-8 (telecommunications).
    [Theory]
    [InlineData("Manitoba", "ca-mb", "accommodation", "CA:gst-rst-mb-accommodation", "12")]
    [InlineData("Manitoba", "ca-mb", "digitalServices", "CA:gst-rst-mb-digital", "12")]
    [InlineData("Saskatchewan", "ca-sk", "accommodation", "CA:gst-pst-sk-accommodation", "11")]
    [InlineData("Saskatchewan", "ca-sk", "digitalServices", "CA:gst-pst-sk-digital", "11")]
    public void PrairieTaxableServiceKind_SoldAsAService_KeepsProvincialTax(string province, string pstAgency, string kind, string codeId, string percent)
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", province, ["ca-cra", pstAgency], "Canada", province, kind, SaleDate, isService: true);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(decimal.Parse(percent, CultureInfo.InvariantCulture), SalesTaxTestRules.PercentOf(Rules, codeId[3..], SaleDate));
    }

    // BC Accommodation page: 8% PST on short-term accommodation, so a room sold as a service carries GST and PST, 13% in all.
    [Fact]
    public void BcAccommodation_SoldAsAService_TakesGstAndEightPercentPst()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "British Columbia", ["ca-cra", "ca-bc"], "Canada", "British Columbia", "accommodation", SaleDate, isService: true);

        Assert.Equal("CA:gst-pst-bc-accommodation", choice.CodeId);
        Assert.Equal(13m, SalesTaxTestRules.PercentOf(Rules, "gst-pst-bc-accommodation", SaleDate));
    }

    // BC Accommodation page, Example 1: a $200 room bears $16 PST at 8% and $6 MRDT at 3%; outside Vancouver's Major Events MRDT the GST is 5% of the room price.
    [Fact]
    public void BcAccommodation_WithMrdt_OwnerPickedCodes()
    {
        var three = Parts("gst-pst-mrdt-3-bc-accommodation", 200.00m, "BC");

        Assert.Equal(("ca-gst", "ca-cra", 10.00m), three.Single(p => p.PartId == "ca-gst"));
        Assert.Equal(("ca-pst-bc-accommodation", "ca-bc", 16.00m), three.Single(p => p.PartId == "ca-pst-bc-accommodation"));
        Assert.Equal(("ca-mrdt-bc-3", "ca-bc", 6.00m), three.Single(p => p.PartId == "ca-mrdt-bc-3"));
        Assert.Equal(16m, SalesTaxTestRules.PercentOf(Rules, "gst-pst-mrdt-3-bc-accommodation", SaleDate));
        Assert.Equal(15m, SalesTaxTestRules.PercentOf(Rules, "gst-pst-mrdt-2-bc-accommodation", SaleDate));
        Assert.All(new[] { "gst-pst-mrdt-2-bc-accommodation", "gst-pst-mrdt-3-bc-accommodation" }, id =>
        {
            Assert.False(Rules.Code(id)!.IsDefault);
            Assert.Null(Rules.Code(id)!.ProductKind);
        });
    }

    // BC food and beverage and retail liquor sellers page: 10% PST on liquor, so $10 of liquor bears $1.00 PST and $0.50 GST.
    [Fact]
    public void BcLiquor_TakesGstAndTenPercentPst()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "British Columbia", ["ca-cra", "ca-bc"], "Canada", "British Columbia", "alcohol", SaleDate);
        var parts = Parts("gst-pst-bc-liquor", 10.00m, "BC");

        Assert.Equal("CA:gst-pst-bc-liquor", choice.CodeId);
        Assert.Equal(("ca-pst-bc-liquor", "ca-bc", 1.00m), parts.Single(p => p.PartId == "ca-pst-bc-liquor"));
        Assert.Equal(15m, SalesTaxTestRules.PercentOf(Rules, "gst-pst-bc-liquor", SaleDate));
    }

    // SK LCT-1: liquor bears the 10% Liquor Consumption Tax on the price before GST instead of PST, filed with the Ministry of Finance.
    [Fact]
    public void SaskatchewanLiquor_TakesGstAndLiquorConsumptionTax()
    {
        TaxChoice choice = SalesTaxTestRules.KindSale("CA", "Saskatchewan", ["ca-cra", "ca-sk"], "Canada", "Saskatchewan", "alcohol", SaleDate);
        var parts = Parts("gst-lct-sk-liquor", 100.00m, "SK");

        Assert.Equal("CA:gst-lct-sk-liquor", choice.CodeId);
        Assert.Equal(("ca-gst", "ca-cra", 5.00m), parts.Single(p => p.PartId == "ca-gst"));
        Assert.Equal(("ca-lct-sk", "ca-sk", 10.00m), parts.Single(p => p.PartId == "ca-lct-sk"));
        Assert.DoesNotContain(parts, p => p.PartId == "ca-pst-sk");
        Assert.Equal(15m, SalesTaxTestRules.PercentOf(Rules, "gst-lct-sk-liquor", SaleDate));
    }

    // Archived Saskatchewan Finance rates page: LCT 10% effective April 2, 2002. BC Provincial Sales Tax Act in force April 1, 2013: accommodation 8% (s. 122), MRDT up to 3% (s. 123), liquor 10% (s. 34).
    [Fact]
    public void AccommodationAndLiquorRateStartDates()
    {
        Assert.Null(Rules.Part("ca-lct-sk")!.PercentOn(new DateTime(2002, 4, 1)));
        Assert.Equal(10m, Rules.Part("ca-lct-sk")!.PercentOn(new DateTime(2002, 4, 2)));
        Assert.Equal(8m, Rules.Part("ca-pst-bc-accommodation")!.PercentOn(new DateTime(2013, 4, 1)));
        Assert.Equal(3m, Rules.Part("ca-mrdt-bc-3")!.PercentOn(new DateTime(2013, 4, 1)));
        Assert.Equal(10m, Rules.Part("ca-pst-bc-liquor")!.PercentOn(new DateTime(2013, 4, 1)));
    }
}
