using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Utilities;
using QuestPDF.Fluent;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>The PDF a Saudi or UAE invoice goes out as: the printout, and for Saudi Arabia the XML ZATCA cleared or was reported inside it.</summary>
public static class GulfPdfFiles
{
    public const string XmlMediaType = "text/xml";

    public static bool Covers(EInvoiceRecord? record) => record?.Country is EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates;

    /// <summary>The invoice's PDF, or null when its country has no Gulf printout.</summary>
    public static byte[]? Invoice(CompanyData data, Invoice invoice) => invoice.EInvoice?.Country switch
    {
        EInvoiceCountry.SaudiArabia => WithXml(GulfInvoicePdf.Render(SaudiPrintout.Invoice(data, invoice)), invoice.EInvoice, invoice.InvoiceNumber),
        EInvoiceCountry.UnitedArabEmirates => GulfInvoicePdf.Render(UaePrintout.Invoice(data, invoice)),
        _ => null
    };

    /// <summary>A Saudi credit or debit note's PDF, or null for any other note, which prints from its template.</summary>
    public static byte[]? Note(CompanyData data, CorrectionNote note, Invoice original) =>
        note.EInvoice?.Country == EInvoiceCountry.SaudiArabia
            ? WithXml(GulfInvoicePdf.Render(SaudiPrintout.Note(data, note, original)), note.EInvoice, note.Number)
            : null;

    public static string FileName(string number) => SafeFileName.Create(number, "Invoice") + ".pdf";

    /// <summary>The PDF to attach when the invoice is emailed, or null for an invoice outside the Gulf.</summary>
    public static InvoiceEmailFiles? EmailFiles(CompanyData data, Invoice invoice) =>
        Covers(invoice.EInvoice) && invoice.EInvoice!.Status is not (EInvoiceStatus.Rejected or EInvoiceStatus.NotNeeded) && Invoice(data, invoice) is { } pdf
            ? new InvoiceEmailFiles(pdf, FileName(invoice.InvoiceNumber), null, null)
            : null;

    /// <summary>The XML ZATCA holds for the document: the cleared copy for a tax invoice, or the signed file that was reported.</summary>
    public static byte[]? ZatcaXml(EInvoiceRecord? record) =>
        record?.Zatca == null || record.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered)
            ? null
            : ZatcaRoute.ClearedXml(record) ?? record.File;

    private static byte[] WithXml(byte[] pdf, EInvoiceRecord? record, string number)
    {
        if (ZatcaXml(record) is not { } xml)
            return pdf;
        QuestPdfSetup.Apply();
        var name = SafeFileName.Create(number, "Invoice") + ".xml";
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-ZATCA-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "printout.pdf");
            var file = Path.Combine(folder, name);
            var output = Path.Combine(folder, "invoice.pdf");
            File.WriteAllBytes(input, pdf);
            File.WriteAllBytes(file, xml);
            var made = DateTime.SpecifyKind(record!.IssuedAt ?? EInvoiceIssuer.Clock.GetUtcNow().UtcDateTime, DateTimeKind.Utc);

            DocumentOperation.LoadFile(input)
                .AddAttachment(new DocumentOperation.DocumentAttachment
                {
                    Key = name,
                    FilePath = file,
                    AttachmentName = name,
                    MimeType = XmlMediaType,
                    Description = "ZATCA e-invoice " + number,
                    CreationDate = made,
                    ModificationDate = made,
                    Relationship = DocumentOperation.DocumentAttachmentRelationship.Source
                })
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
}
