using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Mexico: every invoice is a CFDI 4.0, stamped through the business's own Facturapi organization.</summary>
public sealed class MexicoModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
{
    public EInvoiceCountry Country => EInvoiceCountry.Mexico;

    public void Prepare(CompanyData data, EInvoiceDocument document) => CfdiPayload.Prepare(data, document);

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.Cfdi40;

    // CFDI 4.0's own rules, which the checks below and the SAT apply, replace EN 16931's.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) =>
        [.. MexicoChecks.Run(data, document), .. CfdiCancellation.Check(data, document)];

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) =>
        MexicoDocuments.KindOf(data, document) == CfdiKind.Cancellation
            ? CfdiCancellation.Write(data, document, record)
            : CfdiPayload.Write(data, document, record, CfdiRelations.For(data, document));

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new FacturapiRoute(context);

    // A printed CFDI carries its folio fiscal, seals and QR code, which only the stamp gives.
    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) =>
        MexicoDocuments.KindOf(data, document) != CfdiKind.Cancellation;
}
