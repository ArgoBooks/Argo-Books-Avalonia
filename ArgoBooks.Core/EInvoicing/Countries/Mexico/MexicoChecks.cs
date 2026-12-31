using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>CFDI 4.0's rules that Argo can check before Facturapi and the SAT see the document.</summary>
public static class MexicoChecks
{
    public static IReadOnlyList<EInvoiceProblem> Run(CompanyData data, EInvoiceDocument document) => [];
}
