using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.InvoiceTemplates;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

public class GermanFileTests
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Fx = ZugferdPdf.XmpNamespace;
    private static readonly XNamespace PdfaId = "http://www.aiim.org/pdfa/ns/id/";
    private static readonly XNamespace PdfaSchema = "http://www.aiim.org/pdfa/ns/schema#";
    private static readonly XNamespace PdfaProperty = "http://www.aiim.org/pdfa/ns/property#";

    [Theory]
    [InlineData(GermanEInvoiceFormat.XRechnungUbl)]
    [InlineData(GermanEInvoiceFormat.XRechnungCii)]
    public void XRechnung_PassesTheRules_AndReadsBack(GermanEInvoiceFormat format)
    {
        using var test = new GermanTestData(format);
        var document = test.Document();

        Assert.Empty(EInvoiceChecks.Run(document, EInvoiceProfile.XRechnung));
        Assert.Empty(GermanTestData.Module.Check(test.Data, document));
        var file = GermanTestData.Module.Write(test.Data, document, new EInvoiceRecord());

        Assert.Equal(GermanFormats.ToRecord(format), file.Format);
        Assert.Equal("Nordwind - INV-7 - Kunde.xml", file.FileName);
        Assert.Equal("application/xml", file.MediaType);
        var read = EInvoiceModules.TryRead(file.Content, file.FileName)!;
        Assert.Equal(format == GermanEInvoiceFormat.XRechnungUbl ? EInvoiceSourceFormat.Ubl : EInvoiceSourceFormat.Cii, read.Source!.Format);
        Assert.Equal(EInvoiceProfiles.XRechnungId, read.Specification);
        Assert.Equal("04011000-12345-34", read.BuyerReference);
        Assert.Equal(document.Number, read.Number);
        Assert.Equal(document.Totals.Payable, read.Totals.Payable);
        Assert.Equal(document.IssueDate, read.Delivery!.Date);
        Assert.Empty(EInvoiceChecks.Run(read, EInvoiceProfile.XRechnung));
    }

    [Fact]
    public void XRechnung_TakesTheCustomerNumberAsBuyerReference_WhenThereIsNoLeitwegId()
    {
        using var test = new GermanTestData(GermanEInvoiceFormat.XRechnungUbl);
        test.Data.Customers[0].EInvoicing!.BuyerReference = null;

        var document = test.Document();

        Assert.Equal("CUS-1", document.BuyerReference);
        Assert.Empty(EInvoiceChecks.Run(document, EInvoiceProfile.XRechnung));
    }

    [Fact]
    public void Zugferd_LeavesTheBuyerReferenceAlone()
    {
        using var test = new GermanTestData(GermanEInvoiceFormat.Zugferd);
        test.Data.Customers[0].EInvoicing!.BuyerReference = null;

        Assert.Null(test.Document().BuyerReference);
    }

    [Fact]
    public void Zugferd_IsAPdfA3WithFacturXAttachedAsAlternative_AndTheFacturXMetadata()
    {
        using var test = new GermanTestData();
        var document = test.Document();

        var file = GermanTestData.Module.Write(test.Data, document, new EInvoiceRecord());

        Assert.Equal(EInvoiceFormat.Zugferd, file.Format);
        Assert.Equal("Nordwind - INV-7 - Kunde.pdf", file.FileName);
        Assert.Equal("application/pdf", file.MediaType);
        Assert.True(PdfEmbeddedFiles.IsPdf(file.Content));

        var attachment = Assert.Single(PdfEmbeddedFiles.Read(file.Content));
        Assert.Equal("factur-x.xml", attachment.Name);
        Assert.Equal("Alternative", attachment.Relationship);
        Assert.Equal("text/xml", attachment.MediaType);
        Assert.True(attachment.IsDocumentLevel);

        var xmp = XDocument.Parse(PdfEmbeddedFiles.Metadata(file.Content)!);
        Assert.Equal("3", xmp.Descendants(PdfaId + "part").Single().Value);
        Assert.Equal("B", xmp.Descendants(PdfaId + "conformance").Single().Value);
        Assert.Equal("INVOICE", xmp.Descendants(Fx + "DocumentType").Single().Value);
        Assert.Equal("factur-x.xml", xmp.Descendants(Fx + "DocumentFileName").Single().Value);
        Assert.Equal("1.0", xmp.Descendants(Fx + "Version").Single().Value);
        Assert.Equal("EN 16931", xmp.Descendants(Fx + "ConformanceLevel").Single().Value);
        var schema = xmp.Descendants(PdfaSchema + "namespaceURI").Single(e => e.Value == ZugferdPdf.XmpNamespace).Parent!;
        Assert.Equal("fx", schema.Element(PdfaSchema + "prefix")!.Value);
        Assert.Equal(["DocumentFileName", "DocumentType", "Version", "ConformanceLevel"],
            schema.Descendants(PdfaProperty + "name").Select(n => n.Value));
        Assert.All(schema.Descendants(PdfaProperty + "category"), c => Assert.Equal("external", c.Value));
    }

    [Fact]
    public void Zugferd_TheAttachedXmlPassesTheRules_AndReadsBack()
    {
        using var test = new GermanTestData();
        var document = test.Document();
        var file = GermanTestData.Module.Write(test.Data, document, new EInvoiceRecord());

        var xml = Assert.Single(PdfEmbeddedFiles.Read(file.Content)).Content;
        var fromXml = new CiiReader().Read(xml);

        Assert.Equal(EInvoiceProfiles.En16931Id, fromXml.Specification);
        Assert.Empty(EInvoiceChecks.Run(fromXml, EInvoiceProfile.ZugferdEn16931));
        Assert.Equal(document.Number, fromXml.Number);
        Assert.Equal(document.Totals.Payable, fromXml.Totals.Payable);
        Assert.Equal(document.VatBreakdown.Select(v => (v.Rate, v.TaxAmount)), fromXml.VatBreakdown.Select(v => (v.Rate, v.TaxAmount)));
        Assert.Equal(document.Buyer.VatId, fromXml.Buyer.VatId);
    }

    [Fact]
    public void ZugferdReader_ReadsTheInvoiceFromThePdf()
    {
        using var test = new GermanTestData();
        var document = test.Document();
        var file = GermanTestData.Module.Write(test.Data, document, new EInvoiceRecord());

        var read = EInvoiceModules.TryRead(file.Content, "Rechnung.pdf")!;

        Assert.Equal(EInvoiceSourceFormat.Zugferd, read.Source!.Format);
        Assert.Equal(EInvoiceProfiles.En16931Id, read.Source.Profile);
        Assert.Equal(file.Content, read.Source.Original);
        Assert.Equal(Assert.Single(PdfEmbeddedFiles.Read(file.Content)).Content, read.Source.EmbeddedXml);
        Assert.Equal(document.Number, read.Number);
        Assert.Equal(document.Seller.Name, read.Seller.Name);
        Assert.Equal(document.Totals.Payable, read.Totals.Payable);
    }

    [Fact]
    public void ZugferdReader_LeavesAPlainPdfAlone()
    {
        using var test = new GermanTestData();
        var plain = GermanInvoicePdf.Render(test.Document(), GermanyModule.LookFor(test.Data, test.Document()), pdfA: false);

        Assert.Empty(PdfEmbeddedFiles.Read(plain));
        Assert.False(new ZugferdReader().CanRead(plain, "Rechnung.pdf"));
        Assert.Null(EInvoiceModules.TryRead(plain, "Rechnung.pdf"));
    }

    [Theory]
    [InlineData(InvoiceTemplateType.Professional)]
    [InlineData(InvoiceTemplateType.Modern)]
    [InlineData(InvoiceTemplateType.Classic)]
    [InlineData(InvoiceTemplateType.Elegant)]
    [InlineData(InvoiceTemplateType.Ribbon)]
    public void ReadablePdf_DrawsEveryTemplateWithItsLogo(InvoiceTemplateType type)
    {
        using var test = new GermanTestData();
        var template = InvoiceTemplateFactory.CreateDefaultTemplates().First(t => t.BaseTemplate == type);
        var document = test.Document();
        document.TypeCode = EInvoiceTypeCodes.CreditNote;

        var pdf = GermanInvoicePdf.Render(document, new GermanInvoicePdf.Look(template, Convert.ToBase64String(Png())), pdfA: true);

        Assert.True(PdfEmbeddedFiles.IsPdf(pdf));
        Assert.Contains("<pdfaid:part>3</pdfaid:part>", PdfEmbeddedFiles.Metadata(pdf));
    }

    [Fact]
    public void FileName_LeavesOffTheLegalFormAndCharactersWindowsRefuses()
    {
        var document = new EInvoiceDocument
        {
            Number = "RE-2026/0142",
            Seller = new EInvoiceParty { Name = "Schreinerei Becker GmbH" },
            Buyer = new EInvoiceParty { Name = "Müller Maschinenbau GmbH & Co. KG" }
        };

        Assert.Equal("Schreinerei Becker - RE-2026-0142 - Müller Maschinenbau.pdf", GermanFiles.FileName(document, ".pdf"));
        Assert.Equal("Bäckerei Schmidt", GermanFiles.ShortName("Bäckerei Schmidt e.K."));
        Assert.Equal("Start", GermanFiles.ShortName("Start UG (haftungsbeschränkt)"));
        Assert.Equal("AG", GermanFiles.ShortName("AG"));
    }

    [Fact]
    public void EmbeddedFiles_AreFoundInsideObjectStreams()
    {
        var xml = Encoding.UTF8.GetBytes("<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>");
        var pdf = PdfWithObjectStream(xml);

        var file = Assert.Single(PdfEmbeddedFiles.Read(pdf));

        Assert.Equal("factur-x.xml", file.Name);
        Assert.Equal("Alternative", file.Relationship);
        Assert.Equal("text/xml", file.MediaType);
        Assert.True(file.IsDocumentLevel);
        Assert.Equal(xml, file.Content);
    }

    // A minimal PDF 1.5 whose catalog and file specification sit in a compressed object stream, as many PDF tools write them.
    private static byte[] PdfWithObjectStream(byte[] xml)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 5 0 R /AF [ 2 0 R ] /Names << /EmbeddedFiles << /Names [ <666163747572 2d782e786d6c> 2 0 R ] >> >> >>",
            "<< /Type /Filespec /F (factur-x.xml) /UF <FEFF00660061006300740075007200 2D0078002E0078006D006C> /AFRelationship /Alternative /EF << /F 3 0 R >> >>"
        };
        var header = $"1 0 2 {objects[0].Length + 1} ";
        var body = string.Join("\n", objects);
        var objectStream = Deflate(Encoding.Latin1.GetBytes(header + body));
        var embedded = Deflate(xml);

        using var pdf = new MemoryStream();
        void Write(string text) => pdf.Write(Encoding.Latin1.GetBytes(text));
        Write("%PDF-1.5\n%\u00e2\u00e3\u00cf\u00d3\n");
        Write($"3 0 obj\n<< /Type /EmbeddedFile /Subtype /text#2Fxml /Filter /FlateDecode /Length {embedded.Length} >>\nstream\n");
        pdf.Write(embedded);
        Write("\nendstream\nendobj\n");
        Write($"4 0 obj\n<< /Type /ObjStm /N 2 /First {header.Length} /Filter /FlateDecode /Length {objectStream.Length} >>\nstream\n");
        pdf.Write(objectStream);
        Write("\nendstream\nendobj\n");
        Write("5 0 obj\n<< /Type /Pages /Kids [] /Count 0 >>\nendobj\n");
        Write("trailer\n<< /Root 1 0 R /Size 6 >>\n%%EOF\n");
        return pdf.ToArray();
    }

    private static byte[] Deflate(byte[] content)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(content);
        return output.ToArray();
    }

    // A 1x1 PNG, enough to put a logo in the header.
    private static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
}
