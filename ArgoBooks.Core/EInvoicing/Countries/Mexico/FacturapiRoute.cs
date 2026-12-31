using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Mexican;

/// <summary>Stamps Mexican CFDIs through the business's own Facturapi organization, follows each to its answer, cancels them with the SAT and stamps payment complements.</summary>
public sealed partial class FacturapiRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    private string? Key => context.Credentials.FacturapiKey?.Trim() is { Length: > 0 } key ? key : null;

    private MexicoEInvoiceSettings? Mexico => context.Settings as MexicoEInvoiceSettings;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceConnectionResult { Ok = false, Summary = FacturapiMessages.KeyRefused });

    public Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        MexicoDocuments.KindOf(context.Company, submission) switch
        {
            CfdiKind.PaymentComplement => SendComplementAsync(submission, cancellationToken),
            CfdiKind.Cancellation => SendCancellationAsync(submission, cancellationToken),
            _ => StampAsync(submission, cancellationToken)
        };

    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        MexicoDocuments.KindOf(context.Company, submission) switch
        {
            CfdiKind.PaymentComplement => PollComplementAsync(submission, cancellationToken),
            CfdiKind.Cancellation => PollCancellationAsync(submission, cancellationToken),
            _ => PollStampAsync(submission, cancellationToken)
        };

    // Facturapi doesn't collect supplier CFDIs, so they come in as files the business adds.
    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);

    private Task<EInvoiceRouteResult> StampAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Stamping is not built yet."));

    private Task<EInvoiceRouteResult> PollStampAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(EInvoiceRouteResult.Retry("Stamping is not built yet."));
}
