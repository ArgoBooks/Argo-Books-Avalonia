using System.Security.Cryptography;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Common;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

public class FatturaPaTests
{
    private static XElement Body(byte[] xml) => XDocument.Load(new MemoryStream(xml)).Root!.Element("FatturaElettronicaBody")!;

    [Theory]
    [InlineData("IT01234567890_FPR01.xml")]
    [InlineData("IT01234567890_FPR03.xml")]
    [InlineData("ITHVQWPH73P42H501Y_00023.xml")]
    public void OfficialSamples_PassTheSchema(string name)
    {
        Assert.Empty(ItalyTestData.Validate(ItalyTestData.FixtureBytes(name)));
    }

    [Fact]
    public void OfficialSample_HashMatchesTheOneSdiPublishes()
    {
        var hash = File.ReadAllText(ItalyTestData.Fixture("Hash_00023.txt")).Trim();
        Assert.Contains(Convert.ToHexString(SHA256.HashData(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00023.xml"))), hash, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reader_ReadsTheConsumerSample()
    {
        var document = new FatturaPaReader().Read(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00023.xml"));

        Assert.Equal(EInvoiceSourceFormat.FatturaPa, document.Source!.Format);
        Assert.Equal("TD01", document.Country.Italy!.DocumentType);
        Assert.Equal("BLDRFL86E05I452D", document.Country.Italy.BuyerCodiceFiscale);
        Assert.True(document.Buyer.IsConsumer);
        Assert.Equal(2, document.Lines.Count);
        Assert.Equal(921.10m, document.Totals.TaxInclusive);
        Assert.Equal(document.VatBreakdown.Sum(v => v.TaxableAmount + v.TaxAmount), document.Totals.TaxInclusive);
    }

    [Fact]
    public void Reader_ReadsTheSignedSampleAndTheBatchSample()
    {
        var signed = new FatturaPaReader().Read(ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_X0024.xml"));
        var batch = new FatturaPaReader().Read(ItalyTestData.FixtureBytes("IT01234567890_FPR02.xml"));

        Assert.Equal(821.06m, signed.Totals.TaxInclusive);
        Assert.Equal("IT01234567890", batch.Seller.VatId);
        Assert.NotEmpty(batch.Lines);
        Assert.NotNull(EInvoiceModules.TryRead(ItalyTestData.FixtureBytes("IT01234567890_FPR01.xml"), "IT01234567890_FPR01.xml"));
    }

    [Fact]
    public void Writer_OrdinaryInvoice_PassesTheSchemaAndAddsUp()
    {
        var (data, invoice) = ItalyTestData.Company();
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);

        Assert.Empty(ItalyTestData.Validate(xml));
        var body = Body(xml);
        var general = body.Element("DatiGenerali")!.Element("DatiGeneraliDocumento")!;
        Assert.Equal("TD01", general.Element("TipoDocumento")!.Value);
        Assert.Equal("41/2026", general.Element("Numero")!.Value);
        Assert.Equal("3843.00", general.Element("ImportoTotaleDocumento")!.Value);
        var summary = body.Element("DatiBeniServizi")!.Element("DatiRiepilogo")!;
        Assert.Equal("22.00", summary.Element("AliquotaIVA")!.Value);
        Assert.Equal("3150.00", summary.Element("ImponibileImporto")!.Value);
        Assert.Equal("693.00", summary.Element("Imposta")!.Value);
        Assert.Equal("MP05", body.Element("DatiPagamento")!.Element("DettaglioPagamento")!.Element("ModalitaPagamento")!.Value);
    }

    [Fact]
    public void Writer_ThenReader_GivesTheSameInvoiceBack()
    {
        var (data, invoice) = ItalyTestData.Company();
        var document = ItalyTestData.Document(data, invoice);
        var read = new FatturaPaReader().Read(FatturaPaWriter.Write(document));

        Assert.Equal(document.Number, read.Number);
        Assert.Equal(document.IssueDate, read.IssueDate);
        Assert.Equal("IT" + ItalyTestData.OwnPartitaIva, read.Seller.VatId);
        Assert.Equal("IT" + ItalyTestData.CustomerPartitaIva, read.Buyer.VatId);
        Assert.Equal("M5UXCR1", read.Country.Italy!.CodiceDestinatario);
        Assert.Equal(document.Lines.Select(l => l.NetAmount), read.Lines.Select(l => l.NetAmount));
        Assert.Equal(3843m, read.Totals.TaxInclusive);
        Assert.Equal(new DateOnly(2027, 1, 14), read.DueDate);
    }

    [Fact]
    public void Writer_TextOutsideLatin1_IsReplacedSoTheSchemaAcceptsIt()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.LineItems[0].Description = "Logo \u201cnuovo\u201d \u2013 \u20ac 50 \u0141\u00f3d\u017a";
        var xml = FatturaPaWriter.Write(ItalyTestData.Document(data, invoice));

        Assert.Empty(ItalyTestData.Validate(xml));
        Assert.Contains("Logo \"nuovo\" - EUR 50 L\u00f3dz", Body(xml).Descendants("Descrizione").First().Value);
    }

    [Fact]
    public void Writer_DiscountsReturnsAndFractions_KeepEveryLineTotalExact()
    {
        var (data, invoice) = ItalyTestData.Company();
        invoice.LineItems =
        [
            new LineItem { Description = "Ore di consulenza", Quantity = 3, UnitPrice = 33.333m, Discount = 5m, TaxCodeId = "IT:standard", Unit = "ore" },
            new LineItem { Description = "Reso", Quantity = -1, UnitPrice = 40m, TaxCodeId = "IT:standard" },
            new LineItem { Description = "Libro", Quantity = 2, UnitPrice = 12.5m, TaxCodeId = "IT:books" }
        ];
        invoice.DiscountAmount = 10m;
        invoice.ShippingAmount = 7.5m;
        var xml = FatturaPaWriter.Write(ItalyTestData.Document(data, invoice));

        Assert.Empty(ItalyTestData.Validate(xml));
        var goods = Body(xml).Element("DatiBeniServizi")!;
        foreach (var row in goods.Elements("DettaglioLinee"))
        {
            var quantity = decimal.Parse(row.Element("Quantita")?.Value ?? "1", System.Globalization.CultureInfo.InvariantCulture);
            var price = decimal.Parse(row.Element("PrezzoUnitario")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            var total = decimal.Parse(row.Element("PrezzoTotale")!.Value, System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(Math.Abs(quantity * price - total), 0m, 0.01m);
        }

        foreach (var summary in goods.Elements("DatiRiepilogo"))
        {
            var rate = summary.Element("AliquotaIVA")!.Value;
            var lines = goods.Elements("DettaglioLinee").Where(l => l.Element("AliquotaIVA")!.Value == rate)
                .Sum(l => decimal.Parse(l.Element("PrezzoTotale")!.Value, System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(lines, decimal.Parse(summary.Element("ImponibileImporto")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        }
        Assert.Contains(goods.Elements("DettaglioLinee"), l => l.Element("TipoCessionePrestazione")?.Value == "SC");
    }

    [Fact]
    public void Writer_ForeignCustomer_GetsTheXCodeAndZeroCap()
    {
        var (data, invoice) = ItalyTestData.Company("IT:eu-business-services");
        var customer = data.Customers[0];
        customer.TaxNumber = "DE123456789";
        customer.Address = new Address { Street = "Hauptstraße 1", City = "Berlin", ZipCode = "10115", Country = "Germany" };
        customer.EInvoicing = null;
        var document = ItalyTestData.Document(data, invoice);
        var xml = FatturaPaWriter.Write(document);

        Assert.Empty(ItalyTestData.Validate(xml));
        Assert.Empty(ItalyChecks.Run(document));
        var header = XDocument.Load(new MemoryStream(xml)).Root!.Element("FatturaElettronicaHeader")!;
        Assert.Equal("XXXXXXX", header.Element("DatiTrasmissione")!.Element("CodiceDestinatario")!.Value);
        Assert.Equal("00000", header.Element("CessionarioCommittente")!.Element("Sede")!.Element("CAP")!.Value);
        Assert.Equal("N2.1", Body(xml).Descendants("Natura").First().Value);
    }

    [Fact]
    public void Problems_CarryPlainTexts()
    {
        var problem = SdiErrors.Problem("00305", EInvoiceProblemSource.TaxSystem, "1.4.1.1.2 IdCodice del CessionarioCommittente non valido: 08976543218 non risulta in Anagrafe Tributaria");

        Assert.Equal("The customer's partita IVA isn't in the Agenzia delle Entrate's register.", problem.Meaning);
        Assert.Equal(EInvoiceFieldTarget.Customer, problem.Field!.Target);
        Assert.Equal("TaxNumber", problem.Field.Name);
        Assert.Contains("08976543218", problem.SystemText);
        Assert.Equal(2, problem.WhatToDo.Count);
        Assert.Equal("SdI found a problem in the file.", SdiErrors.Problem("00999", EInvoiceProblemSource.TaxSystem).Meaning);
    }
}
