using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>Colombia's graphic representation (Resolución 000165 de 2023 article 11): the numbering authorization, the payment terms, the generation and validation times, the CUFE and its QR code, and who made the software and validated the document.</summary>
public static partial class EInvoicePrint
{
    public const string ColombianNotValidated = "SIN VALIDAR. Este documento no es una factura electrónica hasta que la DIAN lo valide.";
    public const string ColombianTestValidation = "Validado en el ambiente de pruebas de la DIAN. No es una factura electrónica válida.";

    /// <summary>The copy of a Colombian invoice: how it is paid, when it was generated and validated, its numbering authorization and its CUFE.</summary>
    private static EInvoicePrintout ColombianInvoice(CompanyData data, Invoice invoice, EInvoiceRecord record)
    {
        var printout = new EInvoicePrintout { BreakOnlyWhenNeeded = true };
        ColombianStatus(printout, record);
        var dian = data.Settings.EInvoicing?.Colombia;
        var credit = invoice.DueDate.Date > invoice.IssueDate.Date;
        var days = (invoice.DueDate.Date - invoice.IssueDate.Date).Days;
        printout.Field("Forma de pago", credit ? $"Crédito a {days} días" : "Contado");
        printout.Field("Medio de pago", DianCodes.Named(DianCodes.PaymentMeans, invoice.EInvoiceDetails?.PaymentMeansCode ?? (credit ? "47" : "10")));
        ColombianTimes(printout, record);
        if (Resolution(dian, DianResolutionKind.Invoice, invoice.InvoiceNumber) is { } resolution)
            printout.Field("Autorización de numeración", ResolutionText(resolution));
        ColombianCodes(printout, record, "CUFE");
        return printout;
    }

    /// <summary>The copy of a nota crédito or débito: the invoice it corrects by number and CUFE, the DIAN concept, then its own CUDE.</summary>
    private static EInvoicePrintout ColombianNote(CorrectionNote note, Invoice? original, EInvoiceRecord record)
    {
        var printout = new EInvoicePrintout { BreakOnlyWhenNeeded = true };
        ColombianStatus(printout, record);
        if (original != null)
            printout.Field("Factura que modifica", $"{original.InvoiceNumber} del {original.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}");
        var concepts = note.Kind == DocumentKind.CreditNote ? DianCodes.CreditConcepts : DianCodes.DebitConcepts;
        printout.Field("Concepto de corrección", DianCodes.Named(concepts, note.DianConcept));
        printout.Field("Motivo", note.ReasonText);
        ColombianTimes(printout, record);
        if (!string.IsNullOrWhiteSpace(note.OriginalSystemId))
            printout.Field("CUFE de la factura que modifica", note.OriginalSystemId);
        ColombianCodes(printout, record, "CUDE");
        return printout;
    }

    /// <summary>The copy of a documento soporte, which prints under the support document's own numbering authorization.</summary>
    public static EInvoicePrintout ColombianSupport(CompanyData data, string number, EInvoiceRecord record, string paymentMeans)
    {
        var printout = new EInvoicePrintout { BreakOnlyWhenNeeded = true };
        ColombianStatus(printout, record);
        printout.Field("Tipo de documento", "Documento soporte en adquisiciones efectuadas a no obligados a facturar");
        printout.Field("Forma de pago", "Contado");
        printout.Field("Medio de pago", DianCodes.Named(DianCodes.PaymentMeans, paymentMeans));
        ColombianTimes(printout, record);
        if (Resolution(data.Settings.EInvoicing?.Colombia, DianResolutionKind.SupportDocument, number) is { } resolution)
            printout.Field("Autorización de numeración", ResolutionText(resolution));
        ColombianCodes(printout, record, "CUDS");
        return printout;
    }

    private static void ColombianStatus(EInvoicePrintout printout, EInvoiceRecord record)
    {
        if (record.Status != EInvoiceStatus.Accepted)
            printout.Notice(ColombianNotValidated);
        else if (record.Environment == EInvoiceEnvironment.Test)
            printout.Notice(ColombianTestValidation);
    }

    private static void ColombianTimes(EInvoicePrintout printout, EInvoiceRecord record)
    {
        printout.Field("Fecha y hora de generación", ColombianTime(record.IssuedAt));
        if (record.Status == EInvoiceStatus.Accepted)
            printout.Field("Fecha y hora de validación DIAN", ColombianTime(record.DecidedAt));
    }

    private static void ColombianCodes(EInvoicePrintout printout, EInvoiceRecord record, string codeName)
    {
        printout.Field("Software", "Argo Books. Proveedor tecnológico: DATAICO S.A.S., NIT 901.223.648-8");
        if (!string.IsNullOrWhiteSpace(record.Ids.Cufe))
            printout.Field(codeName, record.Ids.Cufe);
        if (record.Status == EInvoiceStatus.Accepted && !string.IsNullOrWhiteSpace(record.Ids.DianQrText))
            printout.Qr(record.Ids.DianQrText, "Consulte en catalogo-vpfe.dian.gov.co");
    }

    private static DianResolution? Resolution(ColombiaEInvoiceSettings? dian, DianResolutionKind kind, string number) =>
        dian?.Resolutions.Where(r => r.Document == kind && number.StartsWith(r.Prefix, StringComparison.Ordinal))
            .MaxBy(r => r.Prefix.Length);

    /// <summary>The numbering authorization as the graphic representation must print it: number, date, prefix, range and validity.</summary>
    public static string ResolutionText(DianResolution r) => string.Format(CultureInfo.InvariantCulture,
        "Resolución DIAN No. {0} del {1:dd/MM/yyyy}, prefijo {2} del {3} al {4}, vigencia hasta el {5:dd/MM/yyyy}",
        r.Number, r.Date, r.Prefix, r.From, r.To, r.ValidTo);

    private static string? ColombianTime(DateTime? at)
    {
        if (at is not { } when)
            return null;
        var utc = when.Kind == DateTimeKind.Local ? when.ToUniversalTime() : DateTime.SpecifyKind(when, DateTimeKind.Utc);
        var bogota = utc.AddHours(-5);
        return bogota.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture) + " (UTC-5)";
    }
}
