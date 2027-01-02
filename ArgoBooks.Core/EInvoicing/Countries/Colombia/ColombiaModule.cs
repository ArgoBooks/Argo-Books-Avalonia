using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>Colombia: every invoice, note and documento soporte goes to DIAN for validation through the business's own Dataico account.</summary>
public sealed class ColombiaModule : IEInvoiceCountryModule, IEInvoiceCoreProfile, IEInvoiceAnswersBeforePrinting
{
    public EInvoiceCountry Country => EInvoiceCountry.Colombia;

    public void Prepare(CompanyData data, EInvoiceDocument document)
    {
    }

    public EInvoiceFormat FormatFor(CompanyData data, EInvoiceDocument document) => EInvoiceFormat.DianUbl21;

    // DIAN's own rules, which the checks below and Dataico apply, replace EN 16931's.
    public EInvoiceProfile? CoreProfile(CompanyData data, EInvoiceDocument document) => null;

    public IReadOnlyList<EInvoiceProblem> Check(CompanyData data, EInvoiceDocument document) => ColombiaChecks.Run(data, document);

    public EInvoiceFile Write(CompanyData data, EInvoiceDocument document, EInvoiceRecord record) => DataicoPayload.Write(data, document, record);

    public IEInvoiceRoute? CreateRoute(EInvoiceRouteContext context) => new DataicoRoute(context);

    // A printed Colombian document carries its CUFE and QR code, which only DIAN's validation gives.
    public bool NeedsAnswerBeforePrinting(CompanyData data, EInvoiceDocument document) => true;
}
