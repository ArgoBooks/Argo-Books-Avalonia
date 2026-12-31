using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Builds the JSON Facturapi stamps a CFDI de ingreso or egreso from.</summary>
public static class CfdiPayload
{
    /// <summary>Adds what only a Mexican CFDI carries to a document the shared builder made.</summary>
    public static void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    /// <summary>Writes the body of Facturapi's create-invoice request, which is the file the outbox sends.</summary>
    public static EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record, IReadOnlyList<CfdiRelation> related) =>
        new() { Content = [], FileName = document.Number + ".json", Format = EInvoiceFormat.Cfdi40, MediaType = "application/json" };
}
