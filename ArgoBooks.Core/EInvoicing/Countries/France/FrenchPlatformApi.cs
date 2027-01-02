using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>How a call to the platform ended, in the terms the route acts on.</summary>
public enum FrenchCallOutcome
{
    Done,
    /// <summary>The platform couldn't be reached or didn't answer in time.</summary>
    Unreachable,
    /// <summary>The platform is busy or down for a while, so the call is worth making again later.</summary>
    Busy,
    /// <summary>The client ID or secret was refused.</summary>
    Credentials,
    /// <summary>The platform hasn't finished checking the business's identity, so it refuses to act for it yet.</summary>
    NotVerified,
    /// <summary>The platform refused what was sent, and says why.</summary>
    Refused,
    NotFound
}

/// <summary>One answer from the platform: how it ended, what came back, and the platform's own words when it refused.</summary>
public sealed record FrenchCall<T>(FrenchCallOutcome Outcome, T? Value = default, string? PlatformText = null, int Status = 0)
{
    public bool Ok => Outcome == FrenchCallOutcome.Done;

    /// <summary>Whether a later try may work: an outage, a rate limit or a check still under way.</summary>
    public bool Passing => Outcome is FrenchCallOutcome.Unreachable or FrenchCallOutcome.Busy;

    public static FrenchCall<T> Done(T value) => new(FrenchCallOutcome.Done, value);

    /// <summary>The same failure, for a call whose answer has another type.</summary>
    public FrenchCall<TOther> As<TOther>() => new(Outcome, default, PlatformText, Status);
}

/// <summary>The business's company as the platform holds it.</summary>
public sealed record FrenchPlatformAccount(
    string? CompanyName,
    string? Siren,
    EInvoiceEnvironment Environment,
    FrenchVerification Verification,
    bool VerificationFailed,
    FrenchVatRegime? VatRegime,
    bool VatOnDebits);

/// <summary>An address the business receives e-invoices at, as the platform registered it in a directory.</summary>
public sealed record FrenchReceivingAddress(string Identifier, DateTime? Since, bool Live, string? Problem);

/// <summary>One lifecycle event the platform recorded on an invoice, sent or received.</summary>
public sealed record FrenchPlatformEvent(
    string Id,
    string InvoiceId,
    string RawCode,
    int? Code,
    DateTime At,
    string? Text,
    string? ReasonCode,
    string? Note,
    decimal? Amount,
    List<FrenchRateAmount>? ByRate);

public sealed record FrenchEventPage(IReadOnlyList<FrenchPlatformEvent> Events, bool More);

/// <summary>An invoice the platform holds, with the events it carries.</summary>
public sealed record FrenchPlatformInvoice(string Id, string? ExternalId, DateTime CreatedAt, string? ProcessingRule, IReadOnlyList<FrenchPlatformEvent> Events);

public sealed record FrenchInvoicePage(IReadOnlyList<FrenchPlatformInvoice> Invoices, bool More);

/// <summary>One e-reporting declaration the platform made for the business, with where it stands with the tax administration.</summary>
public sealed record FrenchDeclaration(string Id, FrenchReportKind Kind, DateOnly From, DateOnly To, FrenchReportState State, DateTime? AnsweredAt);

/// <summary>
/// What Argo asks of a French registered platform, on the business's own account. Each platform has its own client
/// behind this, so the route, the windows and the background work never name one.
/// </summary>
public interface IFrenchPlatformApi
{
    /// <summary>The company the credentials act for, and whether the platform has checked it.</summary>
    Task<FrenchCall<FrenchPlatformAccount>> AccountAsync(CancellationToken cancellationToken);

    Task<FrenchCall<IReadOnlyList<FrenchReceivingAddress>>> ReceivingAddressesAsync(CancellationToken cancellationToken);

    /// <summary>Lists the business's SIREN in the national directory, so other businesses' invoices come to this platform.</summary>
    Task<FrenchCall<FrenchReceivingAddress>> RegisterReceivingAddressAsync(string siren, DateOnly from, CancellationToken cancellationToken);

    /// <summary>Tells the platform the VAT regime, which sets when it passes e-reporting on.</summary>
    Task<FrenchCall<bool>> SetVatRegimeAsync(FrenchVatRegime regime, bool vatOnDebits, CancellationToken cancellationToken);

    /// <summary>What the national directory holds for a SIREN: each address the business receives at.</summary>
    Task<FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>> LookUpAsync(string siren, CancellationToken cancellationToken);

    /// <summary>Hands a Factur-X file to the platform, tagged with Argo's own id so a lost answer can be found again.</summary>
    Task<FrenchCall<FrenchPlatformInvoice>> SendInvoiceAsync(byte[] file, string externalId, CancellationToken cancellationToken);

    /// <summary>The invoice sent with this tag, or null when the platform never got it; invoices it took before <paramref name="since"/> aren't searched.</summary>
    Task<FrenchCall<FrenchPlatformInvoice?>> FindSentAsync(string externalId, DateTime since, CancellationToken cancellationToken);

    /// <summary>Events after <paramref name="afterId"/>, for one invoice or, with no invoice, for the whole account.</summary>
    Task<FrenchCall<FrenchEventPage>> EventsAsync(string? invoiceId, string? afterId, CancellationToken cancellationToken);

    /// <summary>Sends a status the business sets on an invoice, such as Encaissée on its own or Refusée on a supplier's.</summary>
    Task<FrenchCall<FrenchPlatformEvent>> PostStatusAsync(string invoiceId, FrenchStatusEvent status, string currency, CancellationToken cancellationToken);

    /// <summary>Invoices received after <paramref name="afterId"/>, oldest first.</summary>
    Task<FrenchCall<FrenchInvoicePage>> IncomingAsync(string? afterId, CancellationToken cancellationToken);

    /// <summary>The file a received invoice came as.</summary>
    Task<FrenchCall<byte[]>> DownloadAsync(string invoiceId, CancellationToken cancellationToken);

    Task<FrenchCall<bool>> ReportTransactionsAsync(FrenchTransactionReport report, FrenchReportContext context, CancellationToken cancellationToken);

    Task<FrenchCall<bool>> ReportPaymentsAsync(FrenchPaymentReport report, CancellationToken cancellationToken);

    /// <summary>Takes out the data of a declaration the tax administration rejected, so it can be handed over again corrected.</summary>
    Task<FrenchCall<bool>> WithdrawRejectedAsync(string declarationId, FrenchReportKind kind, CancellationToken cancellationToken);

    /// <summary>Asks the platform to declare a period now; null when it had nothing to declare.</summary>
    Task<FrenchCall<FrenchDeclaration?>> DeclareAsync(FrenchReportPeriod period, CancellationToken cancellationToken);

    Task<FrenchCall<IReadOnlyList<FrenchDeclaration>>> DeclarationsAsync(CancellationToken cancellationToken);
}

/// <summary>What a foreign invoice's e-reporting needs about the business itself.</summary>
public sealed record FrenchReportContext(string? Siren, string? VatNumber, IReadOnlyDictionary<string, Model.EInvoiceDocument> Documents);

/// <summary>The client for the business's chosen platform.</summary>
public static class FrenchPlatformApis
{
    /// <summary>Stands in for the platform in tests and the screens tool; null uses the real one.</summary>
    internal static Func<EInvoiceRouteContext, IFrenchPlatformApi?>? Override { get; set; }

    public static IFrenchPlatformApi? For(EInvoiceRouteContext context)
    {
        if (Override is { } stand)
            return stand(context);
        if (context.Settings is not FranceEInvoiceSettings settings)
            return null;
        return settings.Platform switch
        {
            FrenchPlatform.SuperPdp => new SuperPdpApi(context, settings),
            _ => null
        };
    }
}
