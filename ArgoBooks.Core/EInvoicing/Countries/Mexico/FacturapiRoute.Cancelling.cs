using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Mexican;

public sealed partial class FacturapiRoute
{
    private Task<EInvoiceRouteResult> SendCancellationAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Cancelling is not built yet."));

    private Task<EInvoiceRouteResult> PollCancellationAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Cancelling is not built yet."));
}
