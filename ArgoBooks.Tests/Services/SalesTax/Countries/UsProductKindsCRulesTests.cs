using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UsProductKindsCRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Percent(partId, date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static decimal CodeTax(string codeId, decimal amount, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Tax(p.PartId, amount, date));

    private static decimal CodePercent(string codeId, DateTime date) =>
        Rules.Code(codeId)!.Parts.Sum(p => Percent(p.PartId, date)!.Value);

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Exempt kinds carry no state or local tax (PA REV-717; R.I. Gen. Laws 44-18-30(9),(10); SCDOR manual ch. 9; SD DOR health services tax fact; TN SUT manual Aug 2026; TX 96-280 and 94-155; Utah Code 59-12-104(10); Va. Code 58.1-609.10(9); RCW 82.08.0293, 82.08.0281, 82.14.020; WI Pub 201 Part 11.B and 18.B; W. Va. Code 11-15-3a, 11-15-9, 8-13C-4; W.S. 39-15-105 and 39-15-205)")]
    [InlineData("pa-groceries", "PA", "groceries")]
    [InlineData("pa-medicine", "PA", "medicine")]
    [InlineData("pa-clothing", "PA", "clothing")]
    [InlineData("pa-childrens-clothing", "PA", "childrensClothing")]
    [InlineData("ri-groceries", "RI", "groceries")]
    [InlineData("ri-medicine", "RI", "medicine")]
    [InlineData("sc-medicine", "SC", "medicine")]
    [InlineData("sd-medicine", "SD", "medicine")]
    [InlineData("tn-medicine", "TN", "medicine")]
    [InlineData("tx-groceries", "TX", "groceries")]
    [InlineData("tx-medicine", "TX", "medicine")]
    [InlineData("ut-medicine", "UT", "medicine")]
    [InlineData("va-medicine", "VA", "medicine")]
    [InlineData("wa-groceries", "WA", "groceries")]
    [InlineData("wa-medicine", "WA", "medicine")]
    [InlineData("wi-groceries", "WI", "groceries")]
    [InlineData("wi-medicine", "WI", "medicine")]
    [InlineData("wv-groceries", "WV", "groceries")]
    [InlineData("wv-medicine", "WV", "medicine")]
    [InlineData("wy-groceries", "WY", "groceries")]
    [InlineData("wy-medicine", "WY", "medicine")]
    public void ExemptKinds(string codeId, string state, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(state, code.Region);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
        Assert.False(code.KeepsLocalTax);
    }

    [Fact(DisplayName = "TX: groceries are exempt from state and local tax, so 100.00 of food owes 0.00 (Comptroller 96-280: food products are not subject to Texas sales and use tax)")]
    public void Texas_GroceriesExempt()
    {
        TaxCodeRule code = Rules.Code("tx-groceries")!;
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(0.00m, CodeTax("tx-groceries", 100.00m, new DateTime(2027, 3, 15)));
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "TX" && c.ProductKind is "clothing" or "childrensClothing");
    }

    [Fact(DisplayName = "RI: clothing is exempt up to $250 per item; a $275 suit owes 7% of $25 = 1.75 (280-RICR-20-70-6 example 1; R.I. Gen. Laws 44-18-30(27))")]
    public void RhodeIsland_ClothingOver250()
    {
        foreach (var (id, kind) in new[] { ("ri-clothing", "clothing"), ("ri-childrens-clothing", "childrensClothing") })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.Reduced, code.Treatment);
            Assert.Equal("RI", code.Region);
            Assert.Equal(kind, code.ProductKind);
            Assert.Equal(250m, code.ExemptPerItem);
            Assert.False(code.KeepsLocalTax);
            Assert.Equal(["us-ri-state"], code.Parts.Select(p => p.PartId));
        }

        Assert.Equal(1.75m, Tax("us-ri-state", 275.00m - 250m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "SC: unprepared food is exempt from the state tax from 2007-11-01, local taxes still apply (SCDOR manual ch. 21, September 2025)")]
    public void SouthCarolina_GroceriesKeepLocalTax()
    {
        TaxCodeRule code = Rules.Code("sc-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(["us-sc-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal("us-sc", Rules.Part("us-sc-groceries")!.AgencyId);

        Assert.Null(Percent("us-sc-groceries", new DateTime(2007, 10, 31)));
        Assert.Equal(0m, Percent("us-sc-groceries", new DateTime(2007, 11, 1)));
        Assert.Equal(0.00m, Tax("us-sc-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "SD: groceries are taxed at the general rate, so there is no groceries code (SD DOR Sales and Use Tax Guide, July 2026: only SNAP purchases are exempt)")]
    public void SouthDakota_NoGroceriesCode()
    {
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "SD" && c.ProductKind == "groceries");
    }

    [Fact(DisplayName = "TN: food 100.00 at the 4% state rate = 4.00, plus the local rate (TN Sales and Use Tax Manual, August 2026, ch. 18)")]
    public void Tennessee_FoodKeepsLocalTax()
    {
        TaxCodeRule code = Rules.Code("tn-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(["us-tn-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal(4.00m, Tax("us-tn-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "UT: grocery food is 3% statewide, 1.75% state (Utah Code 59-12-103(2)(c), from 2008) plus 1.25% local; 100.00 owes 3.00 (Tax Commission Grocery Food page)")]
    public void Utah_GroceriesStatewideThreePercent()
    {
        TaxCodeRule code = Rules.Code("ut-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(["us-ut-groceries", "us-ut-groceries-local"], code.Parts.Select(p => p.PartId));

        Assert.Null(Percent("us-ut-groceries", new DateTime(2007, 12, 31)));
        Assert.Equal(1.75m, Percent("us-ut-groceries", new DateTime(2008, 1, 1)));
        Assert.Equal(1.25m, Percent("us-ut-groceries-local", new DateTime(2008, 1, 1)));
        Assert.Equal(3m, CodePercent("ut-groceries", new DateTime(2027, 3, 15)));
        Assert.Equal(3.00m, CodeTax("ut-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "VA: food is 2.5% (1.5% state + 1% local) from 2005-07-01 and 1% local only from 2023-01-01; 100.00 owes 1.00 (Virginia Tax Bulletin 22-12)")]
    public void Virginia_GroceriesOnePercent()
    {
        TaxCodeRule code = Rules.Code("va-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(["us-va-groceries", "us-va-groceries-local"], code.Parts.Select(p => p.PartId));

        Assert.Null(Percent("us-va-groceries", new DateTime(2005, 6, 30)));
        Assert.Equal(2.5m, CodePercent("va-groceries", new DateTime(2005, 7, 1)));
        Assert.Equal(2.5m, CodePercent("va-groceries", new DateTime(2022, 12, 31)));
        Assert.Equal(0m, Percent("us-va-groceries", new DateTime(2023, 1, 1)));
        Assert.Equal(1m, CodePercent("va-groceries", new DateTime(2023, 1, 1)));
        Assert.Equal(1.00m, CodeTax("va-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }
}
