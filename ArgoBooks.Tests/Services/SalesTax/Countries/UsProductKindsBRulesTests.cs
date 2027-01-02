using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class UsProductKindsBRulesTests
{
    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Percent(partId, date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Exempt kinds carry no state or local tax (MA DOR guide and c.64H s.6; MD Tax-General 11-206, 11-211; MCL 205.54g; Minn. Stat. 297A.67; RSMo 144.030 and MO DOR pharmacy matrix; MS DOR exemptions; NCDOR E-500 instructions; NDCC 57-39.2-04 and 04.1; Neb. Rev. Stat. 77-2704.24 and 77-2704.09; NJ S&U-4 and TB-63(R); NY TB-ST-283 and TB-ST-193; Ohio ST 2004-01 and tax expenditure report 1.30; OAC 710:65-13-170)")]
    [InlineData("ma-groceries", "MA", "groceries")]
    [InlineData("ma-medicine", "MA", "medicine")]
    [InlineData("md-groceries", "MD", "groceries")]
    [InlineData("md-medicine", "MD", "medicine")]
    [InlineData("mi-groceries", "MI", "groceries")]
    [InlineData("mi-medicine", "MI", "medicine")]
    [InlineData("mn-groceries", "MN", "groceries")]
    [InlineData("mn-medicine", "MN", "medicine")]
    [InlineData("mo-medicine", "MO", "medicine")]
    [InlineData("ms-medicine", "MS", "medicine")]
    [InlineData("nc-medicine", "NC", "medicine")]
    [InlineData("nd-groceries", "ND", "groceries")]
    [InlineData("nd-medicine", "ND", "medicine")]
    [InlineData("ne-groceries", "NE", "groceries")]
    [InlineData("ne-medicine", "NE", "medicine")]
    [InlineData("nj-groceries", "NJ", "groceries")]
    [InlineData("nj-medicine", "NJ", "medicine")]
    [InlineData("nj-clothing", "NJ", "clothing")]
    [InlineData("nj-childrens-clothing", "NJ", "childrensClothing")]
    [InlineData("ny-groceries", "NY", "groceries")]
    [InlineData("ny-medicine", "NY", "medicine")]
    [InlineData("oh-groceries", "OH", "groceries")]
    [InlineData("oh-medicine", "OH", "medicine")]
    [InlineData("ok-medicine", "OK", "medicine")]
    public void ExemptKinds(string codeId, string state, string kind)
    {
        TaxCodeRule code = Rules.Code(codeId)!;
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(state, code.Region);
        Assert.Equal(kind, code.ProductKind);
        Assert.Empty(code.Parts);
    }

    [Fact(DisplayName = "MN: clothing and children's clothing are exempt (Minn. Stat. 297A.67 subd. 8: clothing is exempt)")]
    public void Minnesota_ClothingExempt()
    {
        foreach (var (id, kind) in new[] { ("mn-clothing", "clothing"), ("mn-childrens-clothing", "childrensClothing") })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.Exempt, code.Treatment);
            Assert.Equal("MN", code.Region);
            Assert.Equal(kind, code.ProductKind);
            Assert.Empty(code.Parts);
        }
    }

    [Fact(DisplayName = "MA: clothing is exempt up to $175 per item; a $200 suit owes 6.25% of $25 = 1.56 (MA DOR Sales and Use Tax guide, Apparel)")]
    public void Massachusetts_ClothingOver175()
    {
        foreach (var (id, kind) in new[] { ("ma-clothing", "clothing"), ("ma-childrens-clothing", "childrensClothing") })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.Reduced, code.Treatment);
            Assert.Equal(kind, code.ProductKind);
            Assert.Equal(175m, code.ExemptPerItem);
            Assert.Equal(["us-ma-state"], code.Parts.Select(p => p.PartId));
        }

        Assert.Equal(1.56m, Tax("us-ma-state", 200.00m - 175m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "NY: clothing and footwear under $110 per item are exempt from the 4% state tax; local tax still applies where the county does not exempt it (Publication 718-C, 2/25)")]
    public void NewYork_ClothingUnder110()
    {
        foreach (var (id, kind) in new[] { ("ny-clothing", "clothing"), ("ny-childrens-clothing", "childrensClothing") })
        {
            TaxCodeRule code = Rules.Code(id)!;
            Assert.Equal(TaxTreatment.Reduced, code.Treatment);
            Assert.Equal(kind, code.ProductKind);
            Assert.Equal(110m, code.PriceUnder);
            Assert.True(code.KeepsLocalTax);
            Assert.Equal(["us-ny-clothing"], code.Parts.Select(p => p.PartId));
        }

        Assert.Equal(0m, Percent("us-ny-clothing", new DateTime(2027, 3, 15)));
        Assert.Equal(0.00m, Tax("us-ny-clothing", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "MO: food 100.00 at 1.225% state = 1.23, with local sales taxes on top (MO DOR Sales Tax Reduction on Food; RSMo 144.014 from 1997-10-01)")]
    public void Missouri_Food()
    {
        TaxCodeRule code = Rules.Code("mo-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(["us-mo-groceries"], code.Parts.Select(p => p.PartId));

        Assert.Null(Percent("us-mo-groceries", new DateTime(1997, 9, 30)));
        Assert.Equal(1.225m, Percent("us-mo-groceries", new DateTime(1997, 10, 1)));
        Assert.Equal(1.23m, Tax("us-mo-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "MS: groceries 7% until 2025-06-30 and 5% from 2025-07-01; 100.00 = 5.00 (MS DOR, Reduced Sales Tax on Groceries Begins July 1)")]
    public void Mississippi_Groceries()
    {
        TaxCodeRule code = Rules.Code("ms-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(["us-ms-groceries"], code.Parts.Select(p => p.PartId));

        Assert.Equal(7m, Percent("us-ms-groceries", new DateTime(2025, 6, 30)));
        Assert.Equal(5m, Percent("us-ms-groceries", new DateTime(2025, 7, 1)));
        Assert.Equal(5.00m, Tax("us-ms-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "NC: qualifying food 100.00 at the 2% local food rate = 2.00, and no other state or local rate applies (NCDOR food page)")]
    public void NorthCarolina_Food()
    {
        TaxCodeRule code = Rules.Code("nc-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.False(code.KeepsLocalTax);
        Assert.Equal(["us-nc-groceries"], code.Parts.Select(p => p.PartId));
        Assert.Equal("us-nc", Rules.Part("us-nc-groceries")!.AgencyId);

        Assert.Equal(2.00m, Tax("us-nc-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }

    [Fact(DisplayName = "OK: groceries 4.5% state until 2024-08-28 and 0% from 2024-08-29, local tax still applies (OTC, State Sales Tax on Food and Food Ingredients)")]
    public void Oklahoma_Groceries()
    {
        TaxCodeRule code = Rules.Code("ok-groceries")!;
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal("groceries", code.ProductKind);
        Assert.True(code.KeepsLocalTax);
        Assert.Equal(["us-ok-groceries"], code.Parts.Select(p => p.PartId));

        Assert.Equal(4.5m, Percent("us-ok-groceries", new DateTime(2024, 8, 28)));
        Assert.Equal(0m, Percent("us-ok-groceries", new DateTime(2024, 8, 29)));
        Assert.Equal(0.00m, Tax("us-ok-groceries", 100.00m, new DateTime(2027, 3, 15)));
    }
}
