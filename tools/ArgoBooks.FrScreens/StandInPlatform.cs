using ArgoBooks.Core.EInvoicing.French;

namespace ArgoBooks.FrScreens;

/// <summary>
/// Answers for the platform while the screens are drawn, so no call leaves the machine: a status the owner sends is taken, and
/// everything the background work asks for is out of reach, which leaves the sample data as the design has it.
/// </summary>
internal sealed class StandInPlatform : IFrenchPlatformApi
{
    private static Task<FrenchCall<T>> Away<T>() => Task.FromResult(new FrenchCall<T>(FrenchCallOutcome.Unreachable));

    public Task<FrenchCall<FrenchPlatformAccount>> AccountAsync(CancellationToken cancellationToken) => Away<FrenchPlatformAccount>();

    public Task<FrenchCall<IReadOnlyList<FrenchReceivingAddress>>> ReceivingAddressesAsync(CancellationToken cancellationToken) =>
        Away<IReadOnlyList<FrenchReceivingAddress>>();

    public Task<FrenchCall<FrenchReceivingAddress>> RegisterReceivingAddressAsync(string siren, DateOnly from, CancellationToken cancellationToken) =>
        Away<FrenchReceivingAddress>();

    public Task<FrenchCall<bool>> SetVatRegimeAsync(FrenchVatRegime regime, bool vatOnDebits, CancellationToken cancellationToken) => Away<bool>();

    public Task<FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>> LookUpAsync(string siren, CancellationToken cancellationToken) =>
        Away<IReadOnlyList<FrenchDirectoryEntry>>();

    public Task<FrenchCall<FrenchPlatformInvoice>> SendInvoiceAsync(byte[] file, string externalId, CancellationToken cancellationToken) =>
        Away<FrenchPlatformInvoice>();

    public Task<FrenchCall<FrenchPlatformInvoice?>> FindSentAsync(string externalId, DateTime since, CancellationToken cancellationToken) => Away<FrenchPlatformInvoice?>();

    public Task<FrenchCall<FrenchEventPage>> EventsAsync(string? invoiceId, string? afterId, CancellationToken cancellationToken) => Away<FrenchEventPage>();

    public Task<FrenchCall<FrenchPlatformEvent>> PostStatusAsync(string invoiceId, FrenchStatusEvent status, string currency, CancellationToken cancellationToken) =>
        Task.FromResult(FrenchCall<FrenchPlatformEvent>.Done(new FrenchPlatformEvent("evt_screens_" + status.Code, invoiceId, "fr:" + status.Code, status.Code,
            status.At, null, status.ReasonCode, status.Note, status.Amount, status.ByRate)));

    public Task<FrenchCall<FrenchInvoicePage>> IncomingAsync(string? afterId, CancellationToken cancellationToken) => Away<FrenchInvoicePage>();

    public Task<FrenchCall<byte[]>> DownloadAsync(string invoiceId, CancellationToken cancellationToken) => Away<byte[]>();

    public Task<FrenchCall<bool>> ReportTransactionsAsync(FrenchTransactionReport report, FrenchReportContext context, CancellationToken cancellationToken) =>
        Away<bool>();

    public Task<FrenchCall<bool>> ReportPaymentsAsync(FrenchPaymentReport report, CancellationToken cancellationToken) => Away<bool>();

    public Task<FrenchCall<bool>> WithdrawRejectedAsync(string declarationId, FrenchReportKind kind, CancellationToken cancellationToken) => Away<bool>();

    public Task<FrenchCall<FrenchDeclaration?>> DeclareAsync(FrenchReportPeriod period, CancellationToken cancellationToken) => Away<FrenchDeclaration?>();

    public Task<FrenchCall<IReadOnlyList<FrenchDeclaration>>> DeclarationsAsync(CancellationToken cancellationToken) => Away<IReadOnlyList<FrenchDeclaration>>();
}
