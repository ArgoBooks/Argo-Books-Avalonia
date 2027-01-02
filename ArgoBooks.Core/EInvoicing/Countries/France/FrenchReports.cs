using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>What handing a period of e-reporting to the platform did: the submission it recorded, or why it couldn't.</summary>
public sealed record FrenchReportOutcome(FrenchReportSubmission? Submission, string? Problem, bool Passing)
{
    public bool Ok => Submission != null;
}

/// <summary>Hands a period of e-reporting to the platform, as Send now and the background work both do.</summary>
public static class FrenchReports
{
    /// <summary>
    /// Sends the period's data, then asks the platform to declare it. Data of a period the tax administration rejected is taken out
    /// first, so the corrected figures replace it. The platform keeps data it already holds, so handing a period over twice is safe.
    /// </summary>
    public static async Task<FrenchReportOutcome> HandOverAsync(IFrenchPlatformApi api, CompanyData data, FranceEInvoiceSettings settings,
        FrenchReportPeriod period, DateTime now, CancellationToken cancellationToken)
    {
        var previous = Latest(settings, period);
        if (previous is { State: FrenchReportState.Rejected, PlatformId: { } rejected })
        {
            var withdrawn = await api.WithdrawRejectedAsync(rejected, period.Kind, cancellationToken);
            if (!withdrawn.Ok)
                return Failed(withdrawn);
        }

        var handed = period.Kind == FrenchReportKind.Transactions
            ? await api.ReportTransactionsAsync(FrenchEReporting.Transactions(data, period), ContextFor(data), cancellationToken)
            : await api.ReportPaymentsAsync(FrenchEReporting.Payments(data, period), cancellationToken);
        if (!handed.Ok)
            return Failed(handed);

        // Once the data is in, the platform declares the period on its own schedule even when asking it now fails.
        var declared = await api.DeclareAsync(period, cancellationToken);
        var declaration = declared.Ok ? declared.Value : null;
        var submission = new FrenchReportSubmission
        {
            Kind = period.Kind,
            From = period.From.ToDateTime(TimeOnly.MinValue),
            To = period.To.ToDateTime(TimeOnly.MinValue),
            SentAt = now,
            State = declaration?.State ?? (declared.Ok ? FrenchReportState.Accepted : FrenchReportState.Sent),
            AnsweredAt = declaration?.AnsweredAt ?? (declared.Ok ? now : null),
            PlatformId = declaration?.Id
        };
        settings.Reports.Add(submission);
        return new FrenchReportOutcome(submission, null, false);
    }

    /// <summary>Updates the periods still waiting for the tax administration from the platform's declarations. Returns the ones it rejected.</summary>
    public static IReadOnlyList<FrenchReportSubmission> Apply(FranceEInvoiceSettings settings, IReadOnlyList<FrenchDeclaration> declarations)
    {
        var rejected = new List<FrenchReportSubmission>();
        foreach (var submission in settings.Reports.Where(r => r.State == FrenchReportState.Sent))
        {
            var from = DateOnly.FromDateTime(submission.From);
            var found = declarations.FirstOrDefault(d => submission.PlatformId != null && d.Id == submission.PlatformId)
                        ?? declarations.Where(d => d.Kind == submission.Kind && d.From == from).OrderByDescending(d => d.AnsweredAt).FirstOrDefault();
            if (found == null)
                continue;
            submission.PlatformId = found.Id;
            if (found.State == FrenchReportState.Sent)
                continue;
            submission.State = found.State;
            submission.AnsweredAt = found.AnsweredAt;
            if (found.State == FrenchReportState.Rejected)
            {
                submission.Rejection = FrenchPlatformMessages.ReportRejected;
                rejected.Add(submission);
            }
        }
        return rejected;
    }

    public static FrenchReportSubmission? Latest(FranceEInvoiceSettings settings, FrenchReportPeriod period) =>
        settings.Reports.Where(r => r.Kind == period.Kind && DateOnly.FromDateTime(r.From) == period.From).OrderBy(r => r.SentAt).LastOrDefault();

    /// <summary>The first day the background work hands periods over by itself: the reform's start for the business, or the day Argo began e-invoicing for it if later.</summary>
    public static DateOnly AutomaticFrom(FranceEInvoiceSettings settings)
    {
        var start = FrenchStatuses.SendingStart(settings.Size);
        return settings.StartDate is { } began && DateOnly.FromDateTime(began) > start ? DateOnly.FromDateTime(began) : start;
    }

    private static FrenchReportContext ContextFor(CompanyData data)
    {
        var seller = Seller(data);
        var documents = FrenchEReporting.Documents(data).ToDictionary(d => d.Invoice.Id, d => d.Document);
        return new FrenchReportContext(seller.Siren, seller.Vat, documents);
    }

    private static (string? Siren, string? Vat) Seller(CompanyData data)
    {
        var legal = FrenchIds.Digits(data.Settings.Company.EInvoicing?.LegalRegistrationId);
        var vat = EInvoiceSettingsDraft.HomeRegistration(data)?.Number?.Trim();
        var siren = FrenchIds.IsSiren(legal) ? legal
            : FrenchIds.IsSiret(legal) ? legal[..9]
            : vat is { Length: 13 } && vat.StartsWith("FR", StringComparison.OrdinalIgnoreCase) && FrenchIds.IsSiren(vat[4..]) ? vat[4..] : null;
        return (siren, string.IsNullOrWhiteSpace(vat) ? null : vat.ToUpperInvariant());
    }

    /// <summary>The business's own SIREN, from its registration or its French VAT number.</summary>
    public static string? OwnSiren(CompanyData data) => Seller(data).Siren;

    private static FrenchReportOutcome Failed<T>(FrenchCall<T> call) => new(null, FrenchPlatformMessages.For(call), call.Passing);
}
