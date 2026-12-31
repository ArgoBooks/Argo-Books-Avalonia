using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Nav;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

/// <summary>NAV's samples read with the parties, lines, VAT rows, totals and cited invoices each file states.</summary>
public sealed class NavSampleTests
{
    private static readonly XNamespace D = NavXml.DataNs;
    private static readonly XNamespace B = NavXml.BaseNs;

    private static decimal Amount(XElement? element) => element == null ? 0m : decimal.Parse(element.Value, CultureInfo.InvariantCulture);

    private static DateOnly? Date(XElement? element) => element == null ? null : DateOnly.Parse(element.Value, CultureInfo.InvariantCulture);

    [Theory]
    [MemberData(nameof(NavInvoiceDataTests.Samples), MemberType = typeof(NavInvoiceDataTests))]
    public void EachSample_ReadsAsTheFileStates(string file)
    {
        var bytes = File.ReadAllBytes(Fixture("Data", file));
        var document = new NavInvoiceDataReader().Read(bytes);

        var root = XDocument.Load(new MemoryStream(bytes)).Root!;
        var main = root.Element(D + "invoiceMain")!;
        List<XElement> parts = main.Element(D + "invoice") is { } single ? [single] : [.. main.Elements(D + "batchInvoice").Elements(D + "invoice")];
        var head = parts[0].Element(D + "invoiceHead")!;
        var detail = head.Element(D + "invoiceDetail")!;
        var supplier = head.Element(D + "supplierInfo")!;
        var customer = head.Element(D + "customerInfo");

        Assert.Equal(Date(root.Element(D + "invoiceIssueDate"))!.Value, document.IssueDate);
        Assert.Equal(Date(detail.Element(D + "paymentDate")), document.DueDate);
        Assert.Equal(detail.Element(D + "currencyCode")?.Value ?? "HUF", document.Currency);

        Assert.Equal(supplier.Element(D + "supplierName")!.Value, document.Seller.Name);
        Assert.Equal(supplier.Element(D + "supplierTaxNumber")!.Element(B + "taxpayerId")!.Value, NavTaxNumber.Parse(document.Seller.TaxRegistrationId)?.TaxpayerId);
        Assert.Equal(supplier.Element(D + "supplierAddress")!.Descendants(B + "city").Single().Value, document.Seller.Address.City);
        Assert.Equal(supplier.Element(D + "supplierAddress")!.Descendants(B + "postalCode").Single().Value, document.Seller.Address.PostCode);

        Assert.Equal(customer?.Element(D + "customerVatStatus")?.Value == "PRIVATE_PERSON", document.Buyer.IsConsumer);
        Assert.Equal(customer?.Element(D + "customerName")?.Value ?? string.Empty, document.Buyer.Name);
        Assert.Equal(customer?.Descendants(D + "customerTaxNumber").FirstOrDefault()?.Element(B + "taxpayerId")?.Value,
            NavTaxNumber.Parse(document.Buyer.TaxRegistrationId)?.TaxpayerId);
        Assert.Equal(customer?.Descendants(D + "communityVatNumber").FirstOrDefault()?.Value ?? customer?.Descendants(D + "thirdStateTaxId").FirstOrDefault()?.Value,
            document.Buyer.VatId);

        Assert.Equal(parts.Elements(D + "invoiceReference").Elements(D + "originalInvoiceNumber").Select(n => n.Value).ToList(),
            document.PrecedingInvoices.Select(p => p.Number).ToList());

        var lines = parts.Elements(D + "invoiceLines").Elements(D + "line").ToList();
        Assert.Equal(lines.Select(l => l.Element(D + "lineDescription")?.Value ?? string.Empty).ToList(), document.Lines.Select(l => l.Name).ToList());
        Assert.Equal(lines.Select(l => l.Element(D + "quantity") is { } quantity ? Amount(quantity) : 1m).ToList(), document.Lines.Select(l => l.Quantity).ToList());
        foreach (var (line, read) in lines.Zip(document.Lines))
        {
            var normal = line.Element(D + "lineAmountsNormal");
            if (normal != null || line.Element(D + "lineAmountsSimplified") == null)
                Assert.Equal(Amount(normal?.Element(D + "lineNetAmountData")?.Element(D + "lineNetAmount")), read.NetAmount);
            if (normal?.Element(D + "lineVatRate")?.Element(D + "vatPercentage") is { } percentage && Amount(percentage) > 0)
                Assert.Equal((EInvoiceVatCategories.Standard, (decimal?)(Amount(percentage) * 100m)), (read.VatCategory, read.VatRate));
        }

        var summaries = parts.Elements(D + "invoiceSummary").ToList();
        var normals = summaries.Elements(D + "summaryNormal").ToList();
        if (normals.Count > 0)
        {
            Assert.Equal(normals.Elements(D + "summaryByVatRate")
                    .Select(g => (Amount(g.Element(D + "vatRateNetData")?.Element(D + "vatRateNetAmount")), Amount(g.Element(D + "vatRateVatData")?.Element(D + "vatRateVatAmount"))))
                    .ToList(),
                document.VatBreakdown.Select(b => (b.TaxableAmount, b.TaxAmount)).ToList());
            Assert.Equal(normals.Sum(n => Amount(n.Element(D + "invoiceNetAmount"))), document.Totals.TaxExclusive);
            Assert.Equal(normals.Sum(n => Amount(n.Element(D + "invoiceVatAmount"))), document.Totals.TaxTotal);
            Assert.Equal(document.Totals.TaxExclusive, document.Totals.LineNetTotal);
            if (document.Currency != "HUF")
                Assert.Equal((decimal?)normals.Sum(n => Amount(n.Element(D + "invoiceVatAmountHUF"))), document.Totals.TaxTotalInTaxCurrency);
        }
        else
        {
            Assert.Equal(summaries.Elements(D + "summarySimplified").Select(g => Amount(g.Element(D + "vatContentGrossAmount"))).ToList(),
                document.VatBreakdown.Select(b => b.TaxableAmount + b.TaxAmount).ToList());
            Assert.Equal(document.VatBreakdown.Sum(b => b.TaxableAmount), document.Totals.TaxExclusive);
        }

        // A part that states no gross amount is worth its net plus its VAT.
        Assert.Equal(summaries.Sum(s => s.Element(D + "summaryGrossData") is { } gross ? Amount(gross.Element(D + "invoiceGrossAmount"))
                : Amount(s.Element(D + "summaryNormal")?.Element(D + "invoiceNetAmount")) + Amount(s.Element(D + "summaryNormal")?.Element(D + "invoiceVatAmount"))),
            document.Totals.TaxInclusive);
    }

    [Fact]
    public void ADocumentChangingSeveralInvoices_CitesEachOfThemWithItsOwnVatRow()
    {
        var document = new NavInvoiceDataReader().Read(File.ReadAllBytes(Fixture("Data", "Tobb szamla modositasa egy okirattal.xml")));

        Assert.Equal(["SZ00001", "SZ00002", "SZ00003"], document.PrecedingInvoices.Select(p => p.Number));
        Assert.Equal((EInvoiceTypeCodes.Corrected, "MODIFY", (int?)1), (document.TypeCode, document.Country.Hungary!.Operation, document.Country.Hungary.ModificationIndex));
        Assert.Equal(3, document.VatBreakdown.Count);
    }
}
