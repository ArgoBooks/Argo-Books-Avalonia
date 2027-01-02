using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

public sealed class NavInvoiceDataTests
{
    private static readonly XNamespace D = NavXml.DataNs;
    private static readonly XNamespace B = NavXml.BaseNs;

    private static (EInvoiceDocument Document, byte[] File, XElement Root) Write(Core.Data.CompanyData data, Core.Models.Transactions.Invoice invoice,
        EInvoiceBuildOptions? options = null)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, options ?? new EInvoiceBuildOptions());
        new HungaryModule().Prepare(data, document);
        var file = NavInvoiceDataWriter.Write(data, document);
        return (document, file, XDocument.Load(new MemoryStream(file)).Root!);
    }

    [Fact]
    public void ADomesticInvoice_IsValidInvoiceData()
    {
        var data = Company();
        var (_, file, root) = Write(data, Invoice(data));

        AssertValid(file);
        Assert.Equal("DUNA-2027-0001", root.Element(D + "invoiceNumber")!.Value);
        var supplier = root.Descendants(D + "supplierTaxNumber").Single();
        Assert.Equal(("12345678", "2", "41"), (supplier.Element(B + "taxpayerId")!.Value, supplier.Element(B + "vatCode")!.Value, supplier.Element(B + "countyCode")!.Value));
        Assert.Equal("DOMESTIC", root.Descendants(D + "customerVatStatus").Single().Value);
        Assert.Equal("87654321", root.Descendants(D + "customerTaxNumber").Single().Element(B + "taxpayerId")!.Value);
        Assert.Equal(["0.27", "0.05"], root.Descendants(D + "lineVatRate").Select(r => r.Element(D + "vatPercentage")!.Value));
        Assert.Equal("HOUR", root.Descendants(D + "unitOfMeasure").First().Value);
        Assert.Equal("1", root.Descendants(D + "exchangeRate").Single().Value);
        Assert.Equal("69000.00", root.Descendants(D + "invoiceNetAmount").Single().Value);
        Assert.Equal("16650.00", root.Descendants(D + "invoiceVatAmountHUF").Single().Value);
        Assert.Equal("85650.00", root.Descendants(D + "invoiceGrossAmountHUF").Single().Value);
        Assert.Empty(root.Descendants(D + "invoiceReference"));
    }

    [Fact]
    public void APrivatePerson_IsReportedWithoutNameOrAddress()
    {
        var data = Company();
        var customer = data.Customers[0];
        customer.CompanyName = string.Empty;
        customer.TaxNumber = string.Empty;
        customer.EInvoicing = new Core.EInvoicing.Details.CustomerEInvoiceDetails { IsConsumer = true };
        var (_, file, root) = Write(data, Invoice(data));

        AssertValid(file);
        var info = root.Descendants(D + "customerInfo").Single();
        Assert.Equal(["customerVatStatus"], info.Elements().Select(e => e.Name.LocalName));
        Assert.Equal("PRIVATE_PERSON", info.Value);
    }

    [Fact]
    public void AnEuBusiness_IsOtherWithItsCommunityVatNumber()
    {
        var data = Company();
        var customer = data.Customers[0];
        customer.TaxNumber = "ATU12345678";
        customer.Address = new Address { Street = "Ring 1", City = "Wien", ZipCode = "1010", Country = "Austria" };
        var invoice = Invoice(data);
        invoice.LineItems = [new LineItem { Description = "Szoftver", Quantity = 1, UnitPrice = 50000m, TaxCodeId = "HU:services-abroad" }];
        var (_, file, root) = Write(data, invoice);

        AssertValid(file);
        Assert.Equal("OTHER", root.Descendants(D + "customerVatStatus").Single().Value);
        Assert.Equal("ATU12345678", root.Descendants(D + "customerVatData").Single().Element(D + "communityVatNumber")!.Value);
        Assert.Equal("EUFAD37", root.Descendants(D + "lineVatRate").Single().Descendants(D + "case").Single().Value);
        Assert.Equal("AT", root.Descendants(D + "customerAddress").Single().Descendants(B + "countryCode").Single().Value);
    }

    [Fact]
    public void ACustomerOutsideTheEu_HasAThirdStateTaxId()
    {
        var data = Company();
        var customer = data.Customers[0];
        customer.TaxNumber = "123456789RT0001";
        customer.Address = new Address { Street = "1 Bay St", City = "Toronto", ZipCode = "M5J 2N8", Country = "Canada" };
        var invoice = Invoice(data);
        invoice.LineItems = [new LineItem { Description = "Export", Quantity = 1, UnitPrice = 10000m, TaxCodeId = "HU:export" }];
        var (_, file, root) = Write(data, invoice);

        AssertValid(file);
        Assert.Equal("CA123456789RT0001", root.Descendants(D + "thirdStateTaxId").Single().Value);
        var exemption = root.Descendants(D + "lineVatRate").Single().Element(D + "vatExemption")!;
        Assert.Equal("EAM", exemption.Element(D + "case")!.Value);
        Assert.False(string.IsNullOrWhiteSpace(exemption.Element(D + "reason")!.Value));
    }

    [Fact]
    public void ASmallBusinessExemption_CarriesItsCaseAndReason()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.LineItems = [new LineItem { Description = "Takarítás", Quantity = 1, UnitPrice = 30000m, TaxCodeId = "HU:small-business" }];
        var (_, file, root) = Write(data, invoice);

        AssertValid(file);
        var summary = root.Descendants(D + "summaryByVatRate").Single();
        Assert.Equal("AAM", summary.Descendants(D + "case").Single().Value);
        Assert.Equal("0.00", summary.Descendants(D + "vatRateVatAmount").Single().Value);
    }

    [Fact]
    public void AForeignCurrencyInvoice_CarriesTheRateAndForintAmounts()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.OriginalCurrency = "EUR";
        invoice.LineItems = [new LineItem { Description = "Tanácsadás", Quantity = 2, UnitPrice = 100m, TaxCodeId = "HU:standard" }];
        var (document, file, root) = Write(data, invoice, new EInvoiceBuildOptions { TaxCurrencyRate = _ => 395.5m });

        AssertValid(file);
        Assert.Equal(395.5m, document.TaxCurrencyRate);
        Assert.Equal("EUR", root.Descendants(D + "currencyCode").Single().Value);
        Assert.Equal("395.5", root.Descendants(D + "exchangeRate").Single().Value);
        Assert.Equal("200.00", root.Descendants(D + "lineNetAmount").Single().Value);
        Assert.Equal("79100.00", root.Descendants(D + "lineNetAmountHUF").Single().Value);
        Assert.Equal("21357.00", root.Descendants(D + "invoiceVatAmountHUF").Single().Value);
    }

    [Fact]
    public void DiscountAndShipping_AreLinesOfTheirOwn()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.DiscountAmount = 1000m;
        invoice.ShippingAmount = 2000m;
        var (document, file, root) = Write(data, invoice);

        AssertValid(file);
        var lines = root.Descendants(D + "line").ToList();
        Assert.Equal(NavInvoiceDataWriter.LineCount(document), lines.Count);
        Assert.Contains(lines, l => l.Element(D + "lineExpressionIndicator")!.Value == "false" && l.Descendants(D + "lineNetAmount").Single().Value.StartsWith('-'));
        Assert.Equal(document.Totals.TaxExclusive.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            root.Descendants(D + "invoiceNetAmount").Single().Value);
    }

    public static TheoryData<string> Samples() => [.. Directory.EnumerateFiles(Fixture("Data"), "*.xml").Select(f => Path.GetFileName(f)).Order()];

    /// <summary>NAV's own samples pass the schema set, which proves the set itself, and the reader takes every one of them.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void EachOfficialSample_IsValidAndReads(string file)
    {
        var bytes = File.ReadAllBytes(Fixture("Data", file));
        AssertValid(bytes);

        var reader = new NavInvoiceDataReader();
        Assert.True(reader.CanRead(bytes, file));
        var document = reader.Read(bytes);

        var root = XDocument.Load(new MemoryStream(bytes)).Root!;
        Assert.Equal(root.Element(D + "invoiceNumber")!.Value, document.Number);
        Assert.NotEmpty(document.Seller.Name);
        Assert.Equal(EInvoiceSourceFormat.NavInvoiceData, document.Source!.Format);
        if (root.Descendants(D + "summaryGrossData").FirstOrDefault() is { } gross)
            Assert.Equal(decimal.Parse(gross.Element(D + "invoiceGrossAmount")!.Value, System.Globalization.CultureInfo.InvariantCulture), document.Totals.TaxInclusive);
        Assert.Equal(root.Descendants(D + "invoiceReference").Any(), document.PrecedingInvoices.Count > 0);
    }

    [Fact]
    public void TheModuleRegistry_ReadsInvoiceData()
    {
        var bytes = File.ReadAllBytes(Fixture("Data", "Belfoldi termekertekesites.xml"));

        Assert.Contains(EInvoiceModules.Readers, r => r is NavInvoiceDataReader);
        Assert.Equal(EInvoiceSourceFormat.NavInvoiceData, EInvoiceModules.TryRead(bytes, "a.xml")!.Source!.Format);
    }

    [Fact]
    public void WhatIsWritten_ReadsBack()
    {
        var data = Company();
        var (document, file, _) = Write(data, Invoice(data));

        var read = new NavInvoiceDataReader().Read(file);

        Assert.Equal(document.Number, read.Number);
        Assert.Equal(document.Lines.Count, read.Lines.Count);
        Assert.Equal(document.Totals.TaxInclusive, read.Totals.TaxInclusive);
        Assert.Equal(document.Totals.TaxTotal, read.Totals.TaxTotal);
        Assert.Equal("12345678-2-41", read.Seller.TaxRegistrationId);
        Assert.Equal("87654321-2-13", read.Buyer.TaxRegistrationId);
        Assert.Equal(["S", "S"], read.Lines.Select(l => l.VatCategory));
        Assert.Equal([27m, 5m], read.Lines.Select(l => l.VatRate!.Value));
    }

    [Theory]
    [InlineData("12345678-2-41", "12345678", "2", "41")]
    [InlineData("12345678241", "12345678", "2", "41")]
    [InlineData("HU12345678", "12345678", null, null)]
    [InlineData("12345678", "12345678", null, null)]
    public void TaxNumbers_ReadInEveryForm(string text, string id, string? vat, string? county)
    {
        var number = NavTaxNumber.Parse(text)!;
        Assert.Equal((id, vat, county), (number.TaxpayerId, number.VatCode, number.CountyCode));
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("12345678-9-41")]
    [InlineData("DE123456789")]
    public void TaxNumbers_OtherwiseAreNotHungarian(string text) => Assert.Null(NavTaxNumber.Parse(text));
}
