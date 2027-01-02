using System.Text;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>Makes a ZUGFeRD EN 16931 PDF/A-3b with factur-x.xml attached as Alternative and the Factur-X XMP (Factur-X 1.10, 6.2.2 and 6.3).</summary>
public static class ZugferdPdf
{
    public const string ConformanceLevel = "EN 16931";
    public const string XmpNamespace = "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#";
    public const string XmlMediaType = "text/xml";

    public static byte[] Create(EInvoiceDocument document, byte[] ciiXml, GermanInvoicePdf.Look look, ITranslationProvider? translations = null) =>
        Attach(document, ciiXml, GermanInvoicePdf.Render(document, look, pdfA: true, translations));

    /// <summary>Attaches the CII to a readable PDF/A-3b drawn elsewhere, such as a French facture.</summary>
    public static byte[] Attach(EInvoiceDocument document, byte[] ciiXml, byte[] readable)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-ZUGFeRD-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "readable.pdf");
            var xml = Path.Combine(folder, GermanFiles.FacturXName);
            var output = Path.Combine(folder, "zugferd.pdf");
            File.WriteAllBytes(input, readable);
            File.WriteAllBytes(xml, ciiXml);
            var made = document.IssueDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

            DocumentOperation.LoadFile(input)
                .AddAttachment(new DocumentOperation.DocumentAttachment
                {
                    Key = GermanFiles.FacturXName,
                    FilePath = xml,
                    AttachmentName = GermanFiles.FacturXName,
                    MimeType = XmlMediaType,
                    Description = "Factur-X/ZUGFeRD invoice " + document.Number,
                    CreationDate = made,
                    ModificationDate = made,
                    Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative
                })
                .ExtendMetadata(Xmp())
                .Save(output);
            return File.ReadAllBytes(output);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A temporary file another program still holds is left for Windows to clear.
            }
        }
    }

    /// <summary>The Factur-X extension schema description and its four properties, as rdf:Description elements for the XMP packet.</summary>
    public static string Xmp()
    {
        var properties = new StringBuilder();
        foreach (var (name, description) in new[]
                 {
                     ("DocumentFileName", "The name of the embedded XML document"),
                     ("DocumentType", "The type of the hybrid document in capital letters, e.g. INVOICE or ORDER"),
                     ("Version", "The actual version of the standard applying to the embedded XML document"),
                     ("ConformanceLevel", "The conformance level of the embedded XML document")
                 })
        {
            properties.Append($"""
                                <rdf:li rdf:parseType="Resource">
                                  <pdfaProperty:name>{name}</pdfaProperty:name>
                                  <pdfaProperty:valueType>Text</pdfaProperty:valueType>
                                  <pdfaProperty:category>external</pdfaProperty:category>
                                  <pdfaProperty:description>{description}</pdfaProperty:description>
                                </rdf:li>

                """);
        }

        return $"""
            <rdf:Description xmlns:pdfaExtension="http://www.aiim.org/pdfa/ns/extension/" xmlns:pdfaSchema="http://www.aiim.org/pdfa/ns/schema#" xmlns:pdfaProperty="http://www.aiim.org/pdfa/ns/property#" rdf:about="">
              <pdfaExtension:schemas>
                <rdf:Bag>
                  <rdf:li rdf:parseType="Resource">
                    <pdfaSchema:schema>Factur-X PDFA Extension Schema</pdfaSchema:schema>
                    <pdfaSchema:namespaceURI>{XmpNamespace}</pdfaSchema:namespaceURI>
                    <pdfaSchema:prefix>fx</pdfaSchema:prefix>
                    <pdfaSchema:property>
                      <rdf:Seq>
            {properties}          </rdf:Seq>
                    </pdfaSchema:property>
                  </rdf:li>
                </rdf:Bag>
              </pdfaExtension:schemas>
            </rdf:Description>
            <rdf:Description xmlns:fx="{XmpNamespace}" rdf:about="">
              <fx:DocumentType>INVOICE</fx:DocumentType>
              <fx:DocumentFileName>{GermanFiles.FacturXName}</fx:DocumentFileName>
              <fx:Version>1.0</fx:Version>
              <fx:ConformanceLevel>{ConformanceLevel}</fx:ConformanceLevel>
            </rdf:Description>
            """;
    }

    /// <summary>The invoice XML inside a ZUGFeRD, Factur-X or XRechnung PDF, with the reader that reads it, or null when the PDF carries none.</summary>
    public static (PdfEmbeddedFile File, IEInvoiceReader Reader)? InvoiceXml(byte[] pdf)
    {
        IEInvoiceReader[] readers = [new CiiReader(), new UblReader()];
        var candidates = PdfEmbeddedFiles.Read(pdf)
            .OrderByDescending(f => KnownNames.Contains(f.Name))
            .ThenByDescending(f => f.IsDocumentLevel);
        foreach (var file in candidates)
        {
            if (readers.FirstOrDefault(r => r.CanRead(file.Content, file.Name)) is { } reader)
                return (file, reader);
        }
        return null;
    }

    // The names the invoice XML takes in Factur-X 1.x, ZUGFeRD 2.x, ZUGFeRD 1.x and the XRECHNUNG reference profile.
    private static readonly HashSet<string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "factur-x.xml", "zugferd-invoice.xml", "xrechnung.xml"
    };
}

/// <summary>Reads a supplier's ZUGFeRD or Factur-X PDF through the XML it carries; in a hybrid invoice the XML is the invoice (BMF 15 October 2024, Rn. 31).</summary>
public sealed class ZugferdReader : IEInvoiceReader
{
    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Zugferd;

    public bool CanRead(byte[] content, string? fileName) => PdfEmbeddedFiles.IsPdf(content) && ZugferdPdf.InvoiceXml(content) != null;

    public EInvoiceDocument Read(byte[] content)
    {
        if (ZugferdPdf.InvoiceXml(content) is not { } found)
            throw new FormatException("The PDF carries no invoice data.");
        var document = found.Reader.Read(found.File.Content);
        document.Source = new EInvoiceSource
        {
            Format = EInvoiceSourceFormat.Zugferd,
            Profile = document.Specification,
            Original = content,
            EmbeddedXml = found.File.Content
        };
        return document;
    }
}
