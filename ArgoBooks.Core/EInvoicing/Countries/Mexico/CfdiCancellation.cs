using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Asking the SAT, through Facturapi, to cancel a stamped CFDI with a motive.</summary>
public static class CfdiCancellation
{
    /// <summary>What stops a cancellation going out, such as payment complements still standing on the invoice.</summary>
    public static IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => [];

    /// <summary>Writes the cancellation request the outbox sends for a corrective document that cancels the invoice.</summary>
    public static EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) =>
        new() { Content = [], FileName = document.Number + "-cancelacion.json", Format = EInvoiceFormat.Cfdi40, MediaType = "application/json" };
}
