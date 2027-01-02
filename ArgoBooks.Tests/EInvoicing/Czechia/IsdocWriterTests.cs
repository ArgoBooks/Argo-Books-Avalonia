using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Czech;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Czechia.CzechTestKit;

namespace ArgoBooks.Tests.EInvoicing.Czechia;

/// <summary>The ISDOC 6.0.2 file a Czech invoice is written as: valid against the official schema and rules, for a VAT payer and for a business outside VAT.</summary>
public class IsdocWriterTests
{
    private static IsdocResult Write(Core.Data.CompanyData data, Invoice invoice, decimal? rate = 25.125m) => IsdocWriter.Write(data, invoice, Options(rate));

    private static void AssertValid(IsdocResult result)
    {
        Assert.Null(result.Problem);
        Assert.Empty(IsdocSchema.Errors(result.Content!));
        Assert.Empty(IsdocRules.Violations(result.Content!));
    }

    [Fact]
    public void AVatPayersInvoice_PassesTheSchemaAndRules_WithItsTaxRecapPerRate()
    {
        var data = Company();
        var result = Write(data, Invoice(data));

        AssertValid(result);
        var root = Root(result);
        Assert.Equal(("6.0.2", "1", "2027-0042", "true"), (root.Attribute("version")!.Value, root.Element(N("DocumentType"))!.Value,
            root.Element(N("ID"))!.Value, root.Element(N("VATApplicable"))!.Value));
        Assert.Equal("2027-03-10", root.Element(N("TaxPointDate"))!.Value);
        Assert.Equal("Děkujeme za objednávku.", root.Element(N("Note"))!.Value);
        Assert.StartsWith("Argo Books ", root.Element(N("IssuingSystem"))!.Value);

        var rows = root.Element(N("TaxTotal"))!.Elements(N("TaxSubTotal"))
            .Select(r => (Percent: r.Element(N("TaxCategory"))!.Element(N("Percent"))!.Value, Taxable: Amount(r.Element(N("TaxableAmount"))), Tax: Amount(r.Element(N("TaxAmount")))))
            .OrderBy(r => r.Percent).ToList();
        Assert.Equal(new[] { ("12", 500m, 60m), ("21", 2000m, 420m) }, rows);
        Assert.Equal(480m, Amount(root.Element(N("TaxTotal"))!.Element(N("TaxAmount"))));
        Assert.Equal(2980m, Amount(root.Element(N("LegalMonetaryTotal"))!.Element(N("PayableAmount"))));
        Assert.All(root.Descendants(N("ClassifiedTaxCategory")), c => Assert.Equal("true", c.Element(N("VATApplicable"))!.Value));
    }

    [Fact]
    public void BothParties_CarryTheirIcoAndDic_AndTheSupplierItsRegisterEntry()
    {
        var data = Company();
        var root = Root(Write(data, Invoice(data)));

        var supplier = root.Element(N("AccountingSupplierParty"))!.Element(N("Party"))!;
        var customer = root.Element(N("AccountingCustomerParty"))!.Element(N("Party"))!;
        Assert.Equal((SellerIco, SellerDic), (supplier.Element(N("PartyIdentification"))!.Element(N("ID"))!.Value,
            supplier.Element(N("PartyTaxScheme"))!.Element(N("CompanyID"))!.Value));
        Assert.Equal((BuyerIco, BuyerDic), (customer.Element(N("PartyIdentification"))!.Element(N("ID"))!.Value,
            customer.Element(N("PartyTaxScheme"))!.Element(N("CompanyID"))!.Value));
        Assert.Equal(RegisterEntry, supplier.Element(N("RegisterIdentification"))!.Element(N("Preformatted"))!.Value);
        Assert.Equal(("Vinohradská", "1234/56", "CZ"), (supplier.Element(N("PostalAddress"))!.Element(N("StreetName"))!.Value,
            supplier.Element(N("PostalAddress"))!.Element(N("BuildingNumber"))!.Value,
            supplier.Element(N("PostalAddress"))!.Element(N("Country"))!.Element(N("IdentificationCode"))!.Value));
        Assert.Equal("Odběratel a.s.", customer.Element(N("PartyName"))!.Element(N("Name"))!.Value);
    }

    [Fact]
    public void TheBankDetails_GiveTheAccountBankCodeIbanAndVariableSymbol()
    {
        var data = Company();
        var details = Root(Write(data, Invoice(data))).Element(N("PaymentMeans"))!.Element(N("Payment"))!;

        Assert.Equal(("2980.00", "42"), (details.Element(N("PaidAmount"))!.Value, details.Element(N("PaymentMeansCode"))!.Value));
        var transfer = details.Element(N("Details"))!;
        Assert.Equal(("2027-03-24", "19-2000145399", "0800", "CZ6508000000192000145399", "GIBACZPX", "20270042"),
            (transfer.Element(N("PaymentDueDate"))!.Value, transfer.Element(N("ID"))!.Value, transfer.Element(N("BankCode"))!.Value,
                transfer.Element(N("IBAN"))!.Value, transfer.Element(N("BIC"))!.Value, transfer.Element(N("VariableSymbol"))!.Value));
        Assert.Equal("Česká spořitelna, a.s.", transfer.Element(N("Name"))!.Value);
    }

    [Fact]
    public void APaidInvoice_AndACompanyWithNoAccount_LeaveThePaymentOut()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.AmountPaid = invoice.Total;
        Assert.Null(Root(Write(data, invoice)).Element(N("PaymentMeans")));

        var noAccount = Company();
        noAccount.Settings.Company.Czech!.BankAccount = null;
        var written = Write(noAccount, Invoice(noAccount));
        AssertValid(written);
        Assert.Null(Root(written).Element(N("PaymentMeans")));
    }

    [Fact]
    public void ABusinessOutsideVat_WritesEveryLineOutsideVat_WithNoTaxPointOrDic()
    {
        var data = Company(vatPayer: false);
        var result = Write(data, Invoice(data));

        AssertValid(result);
        var root = Root(result);
        Assert.Equal("false", root.Element(N("VATApplicable"))!.Value);
        Assert.Null(root.Element(N("TaxPointDate")));
        Assert.Null(root.Element(N("AccountingSupplierParty"))!.Element(N("Party"))!.Element(N("PartyTaxScheme")));
        Assert.All(root.Descendants(N("ClassifiedTaxCategory")), c => Assert.Equal(("0", "false"), (c.Element(N("Percent"))!.Value, c.Element(N("VATApplicable"))!.Value)));
        Assert.Equal(0m, Amount(root.Element(N("TaxTotal"))!.Element(N("TaxAmount"))));
        Assert.Equal(2500m, Amount(root.Element(N("LegalMonetaryTotal"))!.Element(N("PayableAmount"))));
    }

    [Fact]
    public void TheUuid_IsTheSameEachTimeTheInvoiceIsWritten_AndDiffersForAnotherNumber()
    {
        var data = Company();
        var invoice = Invoice(data);
        var first = Write(data, invoice);
        invoice.Notes = "Changed after the first copy.";
        var second = Write(data, invoice);
        var other = Write(data, Invoice(data, number: "#2027-0043"));

        Assert.Equal(first.Uuid, second.Uuid);
        Assert.NotEqual(first.Uuid, other.Uuid);
        Assert.NotEqual(Guid.Empty, first.Uuid);
        Assert.Equal(first.Uuid.ToString("D").ToUpperInvariant(), Root(first).Element(N("UUID"))!.Value);
    }

    [Fact]
    public void AnInvoiceInEuros_StatesEveryAmountInCrownsWithItsEuroTwin()
    {
        var data = Company();
        var result = Write(data, Invoice(data, "EUR"), rate: 25.125m);

        AssertValid(result);
        var root = Root(result);
        Assert.Equal(("EUR", "25.125", "1"), (root.Element(N("ForeignCurrencyCode"))!.Value, root.Element(N("CurrRate"))!.Value, root.Element(N("RefCurrRate"))!.Value));
        var totals = root.Element(N("LegalMonetaryTotal"))!;
        Assert.Equal((2980m, 74872.50m), (Amount(totals.Element(N("PayableAmountCurr"))), Amount(totals.Element(N("PayableAmount")))));
        var line = root.Element(N("InvoiceLines"))!.Elements(N("InvoiceLine")).First();
        Assert.Equal((2000m, 50250m, 25125m), (Amount(line.Element(N("LineExtensionAmountCurr"))), Amount(line.Element(N("LineExtensionAmount"))), Amount(line.Element(N("UnitPrice")))));
    }

    [Fact]
    public void AnInvoiceInEuros_WithNoRateToCrowns_SaysSoInsteadOfWriting()
    {
        var data = Company(vatPayer: false);
        var result = Write(data, Invoice(data, "EUR"), rate: null);

        Assert.Null(result.Content);
        Assert.Equal(IsdocWriter.RateMissingMessage, result.Problem);
    }

    [Fact]
    public void TheDiscountAndShipping_BecomeLinesOfTheirOwn_SoTheLinesAddUpToTheTotal()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.DiscountAmount = 100m;
        invoice.ShippingAmount = 150m;
        var result = Write(data, invoice);

        AssertValid(result);
        var root = Root(result);
        var lines = root.Element(N("InvoiceLines"))!.Elements(N("InvoiceLine")).ToList();
        Assert.Contains(lines, l => l.Descendants(N("Description")).Single().Value == "Sleva" && Amount(l.Element(N("LineExtensionAmount"))) < 0);
        Assert.Contains(lines, l => l.Descendants(N("Description")).Single().Value == "Doprava");
        Assert.Equal(lines.Sum(l => Amount(l.Element(N("LineExtensionAmount")))), Amount(root.Element(N("LegalMonetaryTotal"))!.Element(N("TaxExclusiveAmount"))));
        Assert.Equal(lines.Count, lines.Select(l => l.Element(N("ID"))!.Value).Distinct().Count());
    }

    [Fact]
    public void PricesWithTaxIncluded_AreWorkedOutFromTheTop_AndPayTheTotalTheCustomerWasTold()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.PricesIncludeTax = true;
        invoice.LineItems = [new LineItem { Description = "Konzultace", Quantity = 3, UnitPrice = 333.33m, TaxCodeId = "CZ:standard" }];
        var result = Write(data, invoice);

        AssertValid(result);
        var root = Root(result);
        Assert.All(root.Descendants(N("VATCalculationMethod")), m => Assert.Equal("1", m.Value));
        Assert.Equal(999.99m, Amount(root.Element(N("LegalMonetaryTotal"))!.Element(N("PayableAmount"))));
        Assert.Equal("333.33", root.Descendants(N("UnitPriceTaxInclusive")).First().Value);
    }

    [Fact]
    public void ACreditNote_CitesTheInvoiceItCorrects_ByNumberAndUuid()
    {
        var data = Company();
        var original = Invoice(data);
        var note = Invoice(data, number: "#2027-0050");
        note.Id = "INV-50";
        note.EInvoiceDetails = new InvoiceEInvoiceDetails { TypeCode = "381", PrecedingInvoiceId = original.Id };
        var result = Write(data, note);

        AssertValid(result);
        var root = Root(result);
        Assert.Equal("2", root.Element(N("DocumentType"))!.Value);
        Assert.Null(root.Element(N("TaxPointDate")));
        var cited = root.Element(N("OriginalDocumentReferences"))!.Element(N("OriginalDocumentReference"))!;
        Assert.Equal(("2027-0042", Write(data, original).Uuid.ToString("D").ToUpperInvariant()), (cited.Element(N("ID"))!.Value, cited.Element(N("UUID"))!.Value));

        note.EInvoiceDetails.PrecedingInvoiceId = null;
        Assert.Equal(IsdocWriter.OriginalMissingMessage, Write(data, note).Problem);
    }

    [Theory]
    [InlineData("Vinohradská 1234/56", "Vinohradská", "1234/56")]
    [InlineData("Na Příkopě 15", "Na Příkopě", "15")]
    [InlineData("Náměstí Míru", "Náměstí Míru", "")]
    [InlineData(null, "", "")]
    public void AnAddressLine_SplitsIntoStreetAndHouseNumber(string? line, string street, string number) =>
        Assert.Equal((street, number), IsdocWriter.SplitStreet(line));

    [Fact]
    public void AnInvoiceWithNoLines_SaysSoInsteadOfWriting()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.LineItems = [];

        Assert.Equal(IsdocWriter.NoLinesMessage, Write(data, invoice).Problem);
    }

    [Fact]
    public void TheChecks_CatchAFileThatBreaksTheSchemaOrTheSums()
    {
        var data = Company();
        var root = Root(Write(data, Invoice(data)));

        var noUuid = new XElement(root);
        noUuid.Element(N("UUID"))!.Remove();
        Assert.NotEmpty(IsdocSchema.Errors(Bytes(noUuid)));

        var wrongTotal = new XElement(root);
        wrongTotal.Element(N("LegalMonetaryTotal"))!.Element(N("PayableAmount"))!.Value = "1.00";
        Assert.Empty(IsdocSchema.Errors(Bytes(wrongTotal)));
        Assert.NotEmpty(IsdocRules.Violations(Bytes(wrongTotal)));
    }

    private static byte[] Bytes(XElement root)
    {
        using var stream = new MemoryStream();
        new XDocument(root).Save(stream);
        return stream.ToArray();
    }
}
