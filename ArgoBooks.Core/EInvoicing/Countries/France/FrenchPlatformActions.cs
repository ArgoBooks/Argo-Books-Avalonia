using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>What the windows ask of the business's platform at once: a status the owner sets, a directory lookup, a period handed over now.</summary>
public static class FrenchPlatformActions
{
    /// <summary>The clock Send now stamps a submission with; tests set their own.</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>Sends a status the owner set on an invoice the platform holds. Returns null once it went, or the words for why it didn't.</summary>
    public static async Task<string?> SendStatusAsync(CompanyData data, FrenchInvoiceTrack track, FrenchStatusEvent status, string currency,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(track.PlatformInvoiceId))
            return FrenchPlatformMessages.NotOnPlatformYet;
        if (Connected(data) is not { } api)
            return FrenchPlatformMessages.NotConnected;
        var posted = await api.PostStatusAsync(track.PlatformInvoiceId, status, currency, cancellationToken);
        if (!posted.Ok)
            return posted.Passing ? FrenchPlatformMessages.StatusNotSent : FrenchPlatformMessages.For(posted);
        status.PlatformEventId = posted.Value?.Id;
        return null;
    }

    /// <summary>
    /// What the national directory holds for a SIREN, which needs a platform chosen but no sign-in. Throws HttpRequestException when the
    /// platform can't be reached and FrenchPlatformException with the platform's words when it refuses.
    /// </summary>
    public static async Task<IReadOnlyList<FrenchDirectoryEntry>> LookUpAsync(CompanyData data, string siren, CancellationToken cancellationToken = default)
    {
        if (data.Settings.EInvoicing?.France is not { Route: EInvoiceRouteChoice.Live } || FrenchPlatformApis.For(Context(data)) is not { } api)
            throw new FrenchPlatformException(FrenchPlatformMessages.NotConnected);
        var found = await api.LookUpAsync(siren, cancellationToken);
        if (found.Ok)
            return found.Value ?? [];
        if (found.Passing)
            throw new HttpRequestException(found.PlatformText ?? FrenchPlatformMessages.Unreachable);
        return found.Outcome == FrenchCallOutcome.NotFound ? [] : throw new FrenchPlatformException(FrenchPlatformMessages.For(found));
    }

    /// <summary>Hands a period of e-reporting to the platform now, as the window's Send now does, and records the submission.</summary>
    public static async Task<FrenchReportOutcome> SendPeriodAsync(CompanyData data, FrenchReportPeriod period, CancellationToken cancellationToken = default)
    {
        if (Connected(data) is not { } api || data.Settings.EInvoicing?.France is not { } settings)
            return new FrenchReportOutcome(null, FrenchPlatformMessages.NotConnected, false);
        return await FrenchReports.HandOverAsync(api, data, settings, period, Clock.GetUtcNow().UtcDateTime, cancellationToken);
    }

    private static IFrenchPlatformApi? Connected(CompanyData data) =>
        data.Settings.EInvoicing is { France: { Route: EInvoiceRouteChoice.Live, ClientId: { Length: > 0 } } } settings
        && !string.IsNullOrWhiteSpace(settings.Credentials.FrenchPlatformSecret)
            ? FrenchPlatformApis.For(Context(data))
            : null;

    private static EInvoiceRouteContext Context(CompanyData data) => EInvoiceRouteContext.For(data, EInvoiceCountry.France);
}
