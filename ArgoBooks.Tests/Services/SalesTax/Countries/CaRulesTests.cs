using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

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

    private static DateTime Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd)
    {
        DueRule rule = Rules.Agency(agencyId)!.Due.Single(d => d.Frequency == frequency);
        DueException? exception = rule.Exceptions.FirstOrDefault(e => e.PeriodEndMonth == periodEnd.Month);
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
        TaxCodeRule code = Rules.Codes.Single(c => c.Region == "BC" && c.PurchaseKind == "meals");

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
        Assert.Equal(8.8m, quick.Rates.Single(r => r.Option == "services" && r.Region == "ON").Percent);
        Assert.Equal(3.6m, quick.Rates.Single(r => r.Option == "services" && r.Region == "AB").Percent);
        Assert.Equal(1m, quick.CreditPercent);
        Assert.Equal(30000m, quick.CreditLimit);
        Assert.True(quick.ClaimsCapitalPurchases);
    }

    [Fact]
    public void DueDates()
    {
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-cra", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
        Assert.Equal(new DateTime(2027, 2, 28), Due("ca-cra", SalesTaxFrequency.Monthly, new DateTime(2027, 1, 31)));
        Assert.Equal(new DateTime(2027, 3, 31), Due("ca-cra", SalesTaxFrequency.Yearly, new DateTime(2026, 12, 31)));
        Assert.Equal(new DateTime(2027, 4, 30), Due("ca-bc", SalesTaxFrequency.Quarterly, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }
}
