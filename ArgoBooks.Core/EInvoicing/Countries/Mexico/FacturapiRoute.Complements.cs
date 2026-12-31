using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

public sealed partial class FacturapiRoute
{
    private Task<EInvoiceRouteResult> SendComplementAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Payment complements are not built yet."));

    private Task<EInvoiceRouteResult> PollComplementAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Payment complements are not built yet."));
}
