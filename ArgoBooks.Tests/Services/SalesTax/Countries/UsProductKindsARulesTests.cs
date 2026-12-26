using System.Globalization;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value is read from the official pages saved under Sales tax sources\US\{ST}\.
public class UsProductKindsARulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Percent(partId, date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime D(string iso) => DateTime.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static TaxCodeRule KindCode(string state, string kind) =>
        Rules.Codes.Single(c => c.Region == state && c.ProductKind == kind);

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "State and local tax both exempt the kind, so the code is Exempt with no parts (ALDOR 810-6-3-.47.01; Ark. GR-38; A.R.S. 42-5102, 42-5061; CDTFA Regs 1602, 1591; CDOR FYI Sales 4, Medical Exemptions; D.C. Code 47-2001, 47-2005; Fla. Stat. 212.08; Ga. 48-8-3 (47); Iowa food page; Idaho 63-3622N; Indiana SIB 29, 48; KS-1223; KRS 139.485, 139.472)")]
    [InlineData("AL", "medicine")]
    [InlineData("AR", "medicine")]
    [InlineData("AZ", "groceries")]
    [InlineData("AZ", "medicine")]
    [InlineData("CA", "groceries")]
    [InlineData("CA", "medicine")]
    [InlineData("CO", "groceries")]
    [InlineData("CO", "medicine")]
    [InlineData("DC", "groceries")]
    [InlineData("DC", "medicine")]
    [InlineData("FL", "groceries")]
    [InlineData("FL", "medicine")]
    [InlineData("GA", "medicine")]
    [InlineData("IA", "groceries")]
    [InlineData("IA", "medicine")]
    [InlineData("ID", "medicine")]
    [InlineData("IN", "groceries")]
    [InlineData("IN", "medicine")]
    [InlineData("KS", "medicine")]
    [InlineData("KY", "groceries")]
    [InlineData("KY", "medicine")]
    public void ExemptKinds_HaveAnExemptCodeWithNoParts(string state, string kind)
    {
        TaxCodeRule code = KindCode(state, kind);
        Assert.Equal($"{state.ToLowerInvariant()}-{kind}", code.Id);
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Empty(code.Parts);
        Assert.False(code.KeepsLocalTax);
    }

    [Theory(DisplayName = "None of these states exempts clothing outside a sales tax holiday, so no clothing code")]
    [InlineData("AL")]
    [InlineData("AR")]
    [InlineData("AZ")]
    [InlineData("CA")]
    [InlineData("CO")]
    [InlineData("DC")]
    [InlineData("FL")]
    [InlineData("GA")]
    [InlineData("IA")]
    [InlineData("ID")]
    [InlineData("IL")]
    [InlineData("IN")]
    [InlineData("KS")]
    [InlineData("KY")]
    [InlineData("LA")]
    public void Clothing_IsTaxedInFull(string state)
    {
        Assert.DoesNotContain(Rules.Codes, c => c.Region == state && c.ProductKind is "clothing" or "childrensClothing");
    }

    [Fact(DisplayName = "ID: groceries are taxed in full, so no groceries code (Idaho grocery credit offsets the sales tax paid on food)")]
    public void Idaho_GroceriesTaxedInFull()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "ID" && c.ProductKind == "groceries");
    }

    [Fact(DisplayName = "AL: food 2% state from 2025-09-01, 100.00 = 2.00, local food tax still applies (ALDOR notices 2023-09-01 and 2025-09-01)")]
    public void Alabama_GroceriesKeepLocalTax()
    {
        TaxCodeRule code = KindCode("AL", "groceries");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(["us-al-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal(3m, Percent("us-al-groceries", D("2025-08-31")));
        Assert.Equal(2m, Percent("us-al-groceries", D("2025-09-01")));
        Assert.Equal(2.00m, Tax("us-al-groceries", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "AR: food 0.125% from 2019-01-01 (DFA Quarterly 2019 Qtr. 1) and 0% from 2026-01-01 (DFA rate table); city and county taxes still apply (DFA What's New 2025, Act 1008)")]
    public void Arkansas_GroceriesRateHistoryAndLocalTax()
    {
        TaxCodeRule code = KindCode("AR", "groceries");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.True(code.KeepsLocalTax);
        Assert.Null(Percent("us-ar-groceries", D("2018-12-31")));
        Assert.Equal(0.125m, Percent("us-ar-groceries", D("2019-01-01")));
        Assert.Equal(0.125m, Percent("us-ar-groceries", D("2025-06-01")));
        Assert.Equal(0.125m, Percent("us-ar-groceries", D("2025-12-31")));
        Assert.Equal(0m, Percent("us-ar-groceries", D("2026-01-01")));
        Assert.Equal(1.25m, Tax("us-ar-groceries", 1000.00m, D("2025-06-01")));
    }

    [Fact(DisplayName = "GA: food exempt from the 4% state tax from 1998-10-01, local taxes still apply (Ga. DOR 48-8-3 list (57); Dept. of Audits summary)")]
    public void Georgia_GroceriesKeepLocalTax()
    {
        TaxCodeRule code = KindCode("GA", "groceries");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.True(code.KeepsLocalTax);
        Assert.Null(Percent("us-ga-groceries", D("1998-09-30")));
        Assert.Equal(0m, Percent("us-ga-groceries", D("1998-10-01")));
        Assert.Equal(0.00m, Tax("us-ga-groceries", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "IL: food 1%, 0% from 2022-07-01 to 2023-06-30, 1% again to 2025-12-31, then exempt from the state tax (35 ILCS 120/2-10; IDOR FY 2026-03)")]
    public void Illinois_GroceriesRateHistory()
    {
        TaxCodeRule code = KindCode("IL", "groceries");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(1m, Percent("us-il-groceries", D("2022-06-30")));
        Assert.Equal(0m, Percent("us-il-groceries", D("2022-07-01")));
        Assert.Equal(0m, Percent("us-il-groceries", D("2023-06-30")));
        Assert.Equal(1m, Percent("us-il-groceries", D("2023-07-01")));
        Assert.Equal(1m, Percent("us-il-groceries", D("2025-12-31")));
        Assert.Equal(0m, Percent("us-il-groceries", D("2026-01-01")));
        Assert.Equal(1.00m, Tax("us-il-groceries", 100.00m, D("2025-06-01")));
    }

    [Fact(DisplayName = "IL: prescription and nonprescription medicines stay at 1% after 2026-01-01, 100.00 = 1.00 (35 ILCS 120/2-10; IDOR FY 2026-03)")]
    public void Illinois_MedicineOnePercent()
    {
        TaxCodeRule code = KindCode("IL", "medicine");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(["us-il-medicine"], code.Parts.Select(p => p.PartId));
        Assert.Equal(1m, Percent("us-il-medicine", D("2026-01-01")));
        Assert.Equal(1.00m, Tax("us-il-medicine", 100.00m, SaleDate));
    }

    [Fact(DisplayName = "KS: food 4% from 2023-01-01, 2% from 2024-01-01, 0% from 2025-01-01; local taxes still apply (KDOR Pub. KS-1223; Notice 24-21)")]
    public void Kansas_GroceriesRateHistoryAndLocalTax()
    {
        TaxCodeRule code = KindCode("KS", "groceries");
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(6.5m, Percent("us-ks-groceries", D("2022-12-31")));
        Assert.Equal(4m, Percent("us-ks-groceries", D("2023-01-01")));
        Assert.Equal(4m, Percent("us-ks-groceries", D("2023-12-31")));
        Assert.Equal(2m, Percent("us-ks-groceries", D("2024-01-01")));
        Assert.Equal(2m, Percent("us-ks-groceries", D("2024-12-31")));
        Assert.Equal(0m, Percent("us-ks-groceries", D("2025-01-01")));
        Assert.Equal(2.00m, Tax("us-ks-groceries", 100.00m, D("2024-06-01")));
    }

    [Theory(DisplayName = "LA: food and prescription drugs 0% state (LDR R-1002 8/25), parish taxes still apply (R.S. 47:337.9, 47:337.10(D)); a Louisiana business owes LDR")]
    [InlineData("groceries", "us-la-groceries")]
    [InlineData("medicine", "us-la-medicine")]
    public void Louisiana_StateExemptLocalTaxed(string kind, string partId)
    {
        TaxCodeRule code = KindCode("LA", kind);
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal([partId], code.Parts.Select(p => p.PartId));

        TaxPartRule part = Rules.Part(partId)!;
        Assert.Equal("us-la-remote", part.AgencyId);
        Assert.Equal("us-la", part.AgencyForHomeRegion!["LA"]);
        Assert.Equal(0m, part.PercentOn(SaleDate));
    }
}
