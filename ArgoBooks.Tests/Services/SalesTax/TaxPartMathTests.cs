using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class TaxPartMathTests
{
    private static readonly DateTime Date = new(2027, 1, 15);

    private static ResolvedTaxCode Code(string codeId, string province = "ON")
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        return new TaxCodeCatalog(data, SalesTaxTestRules.Service("CA")).Resolve(codeId, Date)
               ?? throw new InvalidOperationException($"{codeId} did not resolve.");
    }

    private static RecordedTaxPart Part(string partId, decimal percent, decimal amount) =>
        new() { AgencyId = "ca-rq", PartId = partId, Name = partId, Percent = percent, Taxable = 100.00m, Amount = amount, ClaimableShare = 1 };

    [Fact]
    public void Compute_TwoParts()
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(Code("CA:gst-qst", "QC"), 100.00m, amountIncludesTax: false);

        Assert.Equal(2, parts.Count);
        Assert.Equal(5.00m, parts.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(9.98m, parts.Single(p => p.PartId == "ca-qst").Amount);
        Assert.Equal(14.98m, TaxPartMath.Tax(parts));
    }

    [Fact]
    public void Compute_PricesIncludeTax()
    {
        List<RecordedTaxPart> hst = TaxPartMath.Compute(Code("CA:hst-on"), 113.00m, amountIncludesTax: true);
        Assert.Equal(13.00m, Assert.Single(hst).Amount);
        Assert.Equal(100.00m, hst[0].Taxable);

        List<RecordedTaxPart> gstQst = TaxPartMath.Compute(Code("CA:gst-qst", "QC"), 114.98m, amountIncludesTax: true);
        Assert.Equal(14.98m, TaxPartMath.Tax(gstQst));
        Assert.Equal(5.00m, gstQst.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(9.98m, gstQst.Single(p => p.PartId == "ca-qst").Amount);
    }

    [Fact]
    public void Compute_PricesIncludeTax_RoundsEachPartOnItsOwn_LikeAnInvoice()
    {
        ResolvedTaxCode gstQst = Code("CA:gst-qst", "QC");

        List<RecordedTaxPart> sale = TaxPartMath.Compute(gstQst, 100.00m, amountIncludesTax: true);
        List<RecordedTaxPart> invoice = InvoiceMath.TaxParts(
            [new LineItem { Quantity = 1, UnitPrice = 100.00m, TaxCodeId = "CA:gst-qst" }], 0m, 0m, 0m, _ => gstQst, pricesIncludeTax: true);

        Assert.Equal(4.35m, sale.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(8.68m, sale.Single(p => p.PartId == "ca-qst").Amount);
        Assert.Equal(13.03m, TaxPartMath.Tax(sale));
        Assert.All(sale, p => Assert.Equal(86.97m, p.Taxable));
        Assert.Equal(sale.Select(p => (p.PartId, p.Amount, p.Taxable)), invoice.Select(p => (p.PartId, p.Amount, p.Taxable)));
    }

    [Fact]
    public void ScaleTo_HandEditedAmount()
    {
        List<RecordedTaxPart> scaled = TaxPartMath.ScaleTo([Part("ca-gst", 5, 5.00m), Part("ca-qst", 9.975m, 9.98m)], 13.01m);

        Assert.Equal(4.34m, scaled[0].Amount);
        Assert.Equal(8.67m, scaled[1].Amount);
        Assert.Equal(13.01m, TaxPartMath.Tax(scaled));
    }

    [Fact]
    public void ScaleTo_ZeroParts()
    {
        List<RecordedTaxPart> zero = TaxPartMath.Compute(Code("CA:gst-qst", "QC"), 0.00m, amountIncludesTax: false);
        Assert.Equal(2, zero.Count);
        Assert.All(zero, p => Assert.Equal(0.00m, p.Amount));

        List<RecordedTaxPart> scaled = TaxPartMath.ScaleTo(zero, 2.00m);

        Assert.Equal(2.00m, scaled[0].Amount);
        Assert.Equal(0.00m, scaled[1].Amount);
    }

    [Fact]
    public void SplitSaved_LeftoverCentToLargest()
    {
        ResolvedTaxCode gstQst = Code("CA:gst-qst", "QC");

        List<RecordedTaxPart> saved1498 = TaxPartMath.SplitSaved(gstQst, 100.00m, 14.98m);
        Assert.Equal(5.00m, saved1498.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(9.98m, saved1498.Single(p => p.PartId == "ca-qst").Amount);

        List<RecordedTaxPart> saved1500 = TaxPartMath.SplitSaved(gstQst, 100.00m, 15.00m);
        Assert.Equal(5.01m, saved1500.Single(p => p.PartId == "ca-gst").Amount);
        Assert.Equal(9.99m, saved1500.Single(p => p.PartId == "ca-qst").Amount);
        Assert.Equal(15.00m, TaxPartMath.Tax(saved1500));
    }

    [Fact]
    public void Tax_LeavesOutReverseCharge()
    {
        var reverse = Part("zz-vat", 20, 20.00m);
        reverse.ReverseCharge = true;

        Assert.Equal(5.00m, TaxPartMath.Tax([Part("ca-gst", 5, 5.00m), reverse]));
    }
}
