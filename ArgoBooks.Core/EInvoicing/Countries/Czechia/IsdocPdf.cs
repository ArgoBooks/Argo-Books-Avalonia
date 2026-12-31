using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;

namespace ArgoBooks.Core.EInvoicing.Czech;

/// <summary>Puts an ISDOC file inside an invoice PDF as ISDOC.PDF does, and names and bundles the files a Czech invoice goes out as.</summary>
public static class IsdocPdf
{
    /// <summary>The name the ISDOC file must have inside the PDF (ISDOC 6.0.2, 3.2).</summary>
    public const string EmbeddedName = "invoice.isdoc";

    public const string MediaType = "text/xml";

    /// <summary>The PDF with the ISDOC file attached to the whole document as /Alternative, since both come from the invoice in the app (ISDOC 6.0.2, 3.2.1); it claims no PDF/A level, which the printed page does not meet.</summary>
    public static byte[] Attach(byte[] pdf, byte[] isdoc, string number, DateTime made)
    {
        QuestPdfSetup.Apply();
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-ISDOC-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var input = Path.Combine(folder, "invoice.pdf");
            var xml = Path.Combine(folder, EmbeddedName);
            var output = Path.Combine(folder, "invoice-isdoc.pdf");
            File.WriteAllBytes(input, pdf);
            File.WriteAllBytes(xml, isdoc);
            var stamp = DateTime.SpecifyKind(made, DateTimeKind.Utc);

            DocumentOperation.LoadFile(input)
                .AddAttachment(new DocumentOperation.DocumentAttachment
                {
                    Key = EmbeddedName,
                    FilePath = xml,
                    AttachmentName = EmbeddedName,
                    MimeType = MediaType,
                    Description = "ISDOC " + number,
                    CreationDate = stamp,
                    ModificationDate = stamp,
                    Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative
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

    /// <summary>The ISDOC.PDF name for an invoice PDF's name, which the standard asks to end in -isdoc.pdf (ISDOC 6.0.2, 3).</summary>
    public static string IsdocPdfName(string pdfName) =>
        pdfName.EndsWith("-isdoc.pdf", StringComparison.OrdinalIgnoreCase) ? pdfName : Path.GetFileNameWithoutExtension(pdfName) + "-isdoc.pdf";

    /// <summary>The separate ISDOC file's name beside an invoice PDF.</summary>
    public static string IsdocName(string pdfName) => Path.GetFileNameWithoutExtension(pdfName) + ".isdoc";

    /// <summary>The files to email for the choice: ISDOC.PDF alone, the PDF with the ISDOC file beside it, or the PDF alone.</summary>
    public static InvoiceEmailFiles Files(CzechInvoiceFile choice, byte[] pdf, string pdfName, IsdocResult? isdoc, string number, DateTime made) =>
        choice switch
        {
            CzechInvoiceFile.PdfWithIsdoc when isdoc?.Content is { } xml => new InvoiceEmailFiles(Attach(pdf, xml, number, made), IsdocPdfName(pdfName), null, null),
            CzechInvoiceFile.PdfAndIsdoc when isdoc?.Content is { } xml => new InvoiceEmailFiles(pdf, pdfName, xml, IsdocName(pdfName)),
            _ => new InvoiceEmailFiles(pdf, pdfName, null, null)
        };

    /// <summary>The files a customer's Czech invoices go out as: the choice last used for them, or ISDOC inside the PDF.</summary>
    public static CzechInvoiceFile ChoiceFor(Customer? customer) => customer?.EInvoicing?.CzechFile ?? CzechInvoiceFile.PdfWithIsdoc;

    /// <summary>Remembers the choice for the customer's next invoice; returns true when it changed.</summary>
    public static bool Remember(CompanyData data, string? customerId, CzechInvoiceFile choice)
    {
        if (data.GetCustomer(customerId ?? string.Empty) is not { } customer || ChoiceFor(customer) == choice)
            return false;
        (customer.EInvoicing ??= new Details.CustomerEInvoiceDetails()).CzechFile = choice;
        data.MarkAsModified();
        return true;
    }
}
