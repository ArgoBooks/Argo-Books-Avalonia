using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Directive 2006/112/EC art. 226(11) asks an invoice without VAT to give the reason, so every exempt or export sale code carries one.
public class EuVatInvoiceNoteTests
{
    [Theory]
    [InlineData("DK")]
    [InlineData("SE")]
    [InlineData("FI")]
    [InlineData("EE")]
    [InlineData("LV")]
    [InlineData("SK")]
    [InlineData("SI")]
    [InlineData("PL")]
    [InlineData("HU")]
    public void ExemptAndExportSales_GiveTheReason(string country)
    {
        SalesTaxRules rules = SalesTaxTestRules.Load(country);

        // Poland taxes exports at a 0% rate shown on the invoice rather than exempting them.
        IEnumerable<TaxCodeRule> codes = rules.Codes.Where(c => c.ForSales
            && (c.Treatment == TaxTreatment.Exempt || (c.Id == "export" && country != "PL") || c.Id == "eu-supply"));

        Assert.All(codes, c => Assert.False(string.IsNullOrWhiteSpace(c.InvoiceNote), $"{country} {c.Id}"));
    }

    [Theory]
    [InlineData("SK")]
    [InlineData("SI")]
    public void ReducedRateCodes_AreMarkedReduced(string country)
    {
        SalesTaxRules rules = SalesTaxTestRules.Load(country);
        string standardPart = country == "SK" ? "sk-vat" : "si-vat";

        IEnumerable<TaxCodeRule> codes = rules.Codes.Where(c => c.ForSales && c.Parts.Count == 1 && c.Parts[0].PartId != standardPart
            && rules.Part(c.Parts[0].PartId)!.PercentOn(new DateTime(2027, 2, 15)) > 0m);

        Assert.NotEmpty(codes);
        Assert.All(codes, c => Assert.Equal(TaxTreatment.Reduced, c.Treatment));
    }

    [Fact]
    public void Slovakia_HasAnIntraCommunitySupplyCode()
    {
        SalesTaxRules rules = SalesTaxTestRules.Load("SK");
        TaxCodeRule code = rules.Code("eu-supply")!;

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("Article 138", code.InvoiceNote);
    }

    [Fact]
    public void Slovenia_SmallTaxpayerSale_CitesArticle94()
    {
        TaxCodeRule code = SalesTaxTestRules.Load("SI").Code("small-business")!;

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.False(code.ForPurchases);
        Assert.Contains("94. člena ZDDV-1", code.InvoiceNote);
    }

    [Fact]
    public void Poland_SmallBusinessAndSplitPayment()
    {
        SalesTaxRules rules = SalesTaxTestRules.Load("PL");

        TaxCodeRule small = rules.Code("small-business")!;
        Assert.Equal(TaxTreatment.Exempt, small.Treatment);
        Assert.Contains("art. 113 ust. 1", small.InvoiceNote);

        TaxCodeRule split = rules.Code("split-payment")!;
        Assert.Equal("pl-vat-23", Assert.Single(split.Parts).PartId);
        Assert.False(split.ForPurchases);
        Assert.Equal("mechanizm podzielonej płatności", split.InvoiceNote);
    }

    [Fact]
    public void Hungary_SmallBusinessSale_CitesSection187()
    {
        Assert.Contains("187. §", SalesTaxTestRules.Load("HU").Code("small-business")!.InvoiceNote);
    }

    [Fact]
    public void Latvia_FreshProduceAt12Percent()
    {
        SalesTaxRules rules = SalesTaxTestRules.Load("LV");
        TaxCodeRule code = rules.Code("reduced-12-fresh-produce")!;

        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(12m, rules.Part(Assert.Single(code.Parts).PartId)!.PercentOn(new DateTime(2027, 2, 15)));
    }

    [Fact]
    public void Romania_CashAccountingLimit()
    {
        SalesTaxRules rules = SalesTaxTestRules.Load("RO");

        Assert.Equal(395000m, rules.Thresholds[0].Amount);
        Assert.Contains(rules.Thresholds, t => t.Amount == 5500000m && t.Currency == "RON");
        Assert.True(rules.FilingMethods.Single(m => m.Id == "regular").CashBasisAllowed);
    }

    [Theory]
    [InlineData("DK")]
    [InlineData("SE")]
    [InlineData("LV")]
    [InlineData("SK")]
    [InlineData("SI")]
    [InlineData("PL")]
    [InlineData("HU")]
    [InlineData("RO")]
    public void ValidatorPasses(string country)
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(SalesTaxTestRules.Load(country)));
    }
}
