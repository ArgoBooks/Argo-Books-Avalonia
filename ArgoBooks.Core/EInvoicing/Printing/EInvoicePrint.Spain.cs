using System.Globalization;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>A Spanish factura rectificativa's particulars under RD 1619/2012 article 15; the VERI*FACTU QR code prints at the top of the page instead.</summary>
public static partial class EInvoicePrint
{
    private static EInvoicePrintout SpanishNote(CorrectionNote note, Invoice? original)
    {
        var printout = new EInvoicePrintout();
        if (original != null)
            printout.Field("Factura rectificada", $"{original.InvoiceNumber}, de {original.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");
        printout.Field("Tipo de rectificación", note.Correction == CorrectionKind.FixDetails ? "Por sustitución" : "Por diferencias");
        printout.Field("Motivo", note.ReasonText);
        return printout;
    }
}
