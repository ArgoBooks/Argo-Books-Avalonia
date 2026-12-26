using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class InvoiceTaxPartsTests
{
    private static readonly DateTime Date = new(2027, 1, 15);

    private static Func<string?, ResolvedTaxCode?> OntarioCodes() => Codes("ON");

    private static Func<string?, ResolvedTaxCode?> Codes(string province)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        var catalog = new TaxCodeCatalog(data, SalesTaxTestRules.Service("CA"));
        return id => catalog.Resolve(id, Date);
    }

    private static LineItem Line(decimal price, string? codeId) =>
        new() { Description = codeId ?? "untaxed", Quantity = 1, UnitPrice = price, TaxCodeId = codeId };

    [Fact]
    public void MixedLinesWithDiscount()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(50.00m, "CA:zero")];
        decimal subtotal = InvoiceMath.Subtotal(lines);
        decimal discount = InvoiceMath.Discount(subtotal, 10, isPercent: true);
        Assert.Equal(15.00m, discount);

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, discount, 0m, 0m, OntarioCodes(), pricesIncludeTax: false);

        Assert.Equal(11.70m, parts.Single(p => p.PartId == "ca-hst-on").Amount);
        Assert.Equal(11.70m, TaxPartMath.Tax(parts));
        decimal total = InvoiceMath.Total(InvoiceMath.TaxableBase(subtotal, discount, 0m, 0m), TaxPartMath.Tax(parts), 0m);
        Assert.Equal(146.70m, total);
    }

    [Fact]
    public void ShippingFollowsLines()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(100.00m, "CA:zero")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 20.00m, OntarioCodes(), pricesIncludeTax: false);

        RecordedTaxPart hst = parts.Single(p => p.PartId == "ca-hst-on");
        Assert.Equal(110.00m, hst.Taxable);
        Assert.Equal(14.30m, hst.Amount);
    }

    [Fact]
    public void LineWithNoCode_AddsNoTax()
    {
        List<LineItem> lines = [Line(100.00m, "CA:hst-on"), Line(100.00m, null)];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, OntarioCodes(), pricesIncludeTax: false);

        Assert.Equal(13.00m, TaxPartMath.Tax(parts));
    }

    [Fact]
    public void PricesIncludeTax_WorksTheTaxOutFromInside()
    {
        List<LineItem> lines = [Line(113.00m, "CA:hst-on")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, OntarioCodes(), pricesIncludeTax: true);

        Assert.Equal(13.00m, Assert.Single(parts).Amount);
    }

    [Fact]
    public void AllZeroRated_ChargesNoTaxAndDoesNotFallBack()
    {
        List<LineItem> lines = [Line(100.00m, "CA:zero"), Line(50.00m, "CA:zero")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, OntarioCodes(), pricesIncludeTax: false);

        Assert.True(InvoiceMath.HasTaxCodes(lines));
        Assert.Equal(0.00m, TaxPartMath.Tax(parts));
        Assert.False(InvoiceMath.HasTaxCodes([Line(100.00m, null)]));
    }

    [Fact]
    public void PricesIncludeTax_SharedPartRoundedOncePerInvoice()
    {
        List<LineItem> lines = [Line(10.01m, "CA:gst"), Line(10.01m, "CA:gst-pst-bc")];

        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, Codes("BC"), pricesIncludeTax: true);

        RecordedTaxPart gst = parts.Single(p => p.PartId == "ca-gst");
        Assert.Equal(0.92m, gst.Amount);
        Assert.Equal(18.47m, gst.Taxable);
        Assert.Equal(0.63m, parts.Single(p => p.PartId == "ca-pst-bc").Amount);
    }
}
