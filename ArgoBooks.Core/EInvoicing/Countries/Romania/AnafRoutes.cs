using System.Net;
using System.Security.Cryptography.X509Certificates;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>The file route: each saved file goes through ANAF's validator, then waits for the owner to upload it in SPV.</summary>
public sealed class AnafFileRoute(EInvoiceRouteContext context) : IEInvoiceRoute
{
    // History and status lines are constants because the details window translates them when it shows them.
    public const string Validated = "Checked by ANAF's validator, ready to upload in SPV";
    public const string ValidatorFound = "ANAF's validator found problems";
    public const string ValidatorUnreachable = "Couldn't reach ANAF's validator, trying again soon";
    public const string NoConnection = "Files are checked with ANAF's validator. To connect, choose to send with your qualified certificate.";
    public const string WaitingForAnswer = "Waiting for you to add ANAF's answer from SPV";

    public Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceConnectionResult { Ok = false, Summary = NoConnection, Environment = EInvoiceEnvironment.Production });

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var check = await AnafRoute.ValidateAsync(context.Http, submission, cancellationToken);
        if (check == null)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = ValidatorUnreachable, Error = ValidatorUnreachable };
        if (!check.Ok)
            return AnafRoute.Refused(check, ValidatorFound);
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Exported, HistoryText = Validated };
    }

    // Without the certificate Argo can't ask ANAF, so an upload made by hand waits for the owner to add ANAF's answer.
    public Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken) =>
        Task.FromResult(new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = TimeSpan.FromHours(6), HistoryText = WaitingForAnswer });

    public Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<IncomingEInvoice>>([]);
}

/// <summary>
/// Sends from Argo on ANAF's certificate host with the business's qualified certificate: upload or uploadb2c, stareMesaj until ok or nok,
/// then descarcare of the signed ZIP at once, since ANAF keeps it only 60 days.
/// </summary>
public sealed class AnafRoute(EInvoiceRouteContext context, IAnafCertificateStore certificates, AnafCertificateClient connect) : IEInvoiceRoute
{
    // History and status lines are constants because the details window translates them when it shows them.
    public const string Connected = "Connected to RO e-Factura with your qualified certificate";
    public const string NoCertificate = "Choose your qualified certificate in Settings";
    public const string CertificateMissing = "Plug in the token with your qualified certificate so Argo can reach ANAF";
    public const string NoCui = "Enter your business's CUI in Settings";
    public const string CouldNotReach = "Couldn't reach ANAF, trying again soon";
    public const string CertificateRefused = "ANAF didn't accept the certificate, check it in Settings";
    public const string Busy = "ANAF asked Argo to slow down, trying again soon";
    public const string Uploaded = "Uploaded to ANAF, waiting for its answer";
    public const string AcceptedSigned = "Accepted by ANAF, its signed copy is saved with the invoice";
    public const string AcceptedNoCopy = "Accepted by ANAF. Argo couldn't download the signed copy, so download it from SPV";
    public const string RejectedByAnaf = "Rejected by ANAF";
    public const string ValidatorFound = "ANAF's validator found problems, so the invoice wasn't uploaded";
    public const string NotFoundYet = "ANAF hasn't listed the upload yet, checking again soon";

    /// <summary>The settings page shows no test system for Romania, so Argo always works on ANAF's production host.</summary>
    public const EInvoiceEnvironment Environment = EInvoiceEnvironment.Production;

    private DateTime Now => context.Clock.GetUtcNow().UtcDateTime;

    private string? Cif => RomanianCui.Of(context.Company)?.Digits;

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        if (Cif is not { } cif)
            return Failed(NoCui);
        if (Certificate() is not { } certificate)
            return Failed(Thumbprint == null ? NoCertificate : CertificateMissing);
        try
        {
            var list = await Client(certificate).ListAsync(1, cif, null, cancellationToken);
            if (list.Error != null && !list.NoMessages)
                return Failed(AnafMessages.Problem(list.Error).Meaning);
            return new EInvoiceConnectionResult { Ok = true, Summary = Connected, Environment = Environment, ValidUntil = certificate.NotAfter.ToUniversalTime() };
        }
        catch (Exception ex) when (Reason(ex, certificate, cancellationToken) is { } reason)
        {
            return Failed(reason);
        }
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        if (Cif is not { } cif)
            return Retry(NoCui);
        if (Certificate() is not { } certificate)
            return Retry(Thumbprint == null ? NoCertificate : CertificateMissing);

        // ANAF checks the file again on upload, so an unreachable validator doesn't hold the upload back.
        if (await ValidateAsync(context.Http, submission, cancellationToken) is { Ok: false } check)
            return Refused(check, ValidatorFound);

        var document = submission.Document;
        var buyerCountry = document.Buyer.Address.CountryCode;
        AnafUpload upload;
        try
        {
            upload = await Client(certificate).UploadAsync(submission.File.Content, IsCreditNote(submission) ? "CN" : "UBL", cif,
                consumer: document.Buyer.IsConsumer, foreignBuyer: !string.IsNullOrEmpty(buyerCountry) && buyerCountry != "RO", cancellationToken);
        }
        catch (Exception ex) when (Reason(ex, certificate, cancellationToken) is { } reason)
        {
            return Retry(reason);
        }

        if (upload.Index is { } index)
            return new EInvoiceRouteResult
            {
                Status = EInvoiceStatus.Sending,
                Ids = new EInvoiceIdentifiers { AnafUploadIndex = index },
                CheckAgainAfter = TimeSpan.FromMinutes(1),
                HistoryText = Uploaded
            };
        if (upload.Errors.FirstOrDefault(AnafMessages.IsAccess) is { } access)
            return Retry(AnafMessages.AccessLine(access));
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Rejected, Problems = AnafMessages.Problems(upload.Errors), HistoryText = RejectedByAnaf };
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.AnafUploadIndex is not { } index)
            return Retry(NotFoundYet);
        if (Certificate() is not { } certificate)
            return Retry(Thumbprint == null ? NoCertificate : CertificateMissing);

        var client = Client(certificate);
        try
        {
            var state = await client.StateAsync(index, cancellationToken);
            switch (state.State)
            {
                case AnafState.Accepted or AnafState.Rejected when state.DownloadId is { } downloadId:
                    return await AnswerAsync(client, state.State == AnafState.Accepted, downloadId, cancellationToken);
                case AnafState.Unreadable:
                    return new EInvoiceRouteResult
                    {
                        Status = EInvoiceStatus.Rejected,
                        HistoryText = RejectedByAnaf,
                        Problems = [Problem("ANAF-NEPRELUAT", state.State, AnafMessages.UnreadableMeaning, AnafMessages.UnreadableStep)]
                    };
                case null when state.Errors.Count > 0:
                    return Retry(state.Errors.FirstOrDefault(AnafMessages.IsAccess) is { } access ? AnafMessages.AccessLine(access) : NotFoundYet);
                default:
                    return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, CheckAgainAfter = NextCheck(record), HistoryText = Uploaded };
            }
        }
        catch (Exception ex) when (Reason(ex, certificate, cancellationToken) is { } reason)
        {
            return Retry(reason);
        }
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        // Throwing rather than returning nothing keeps the outbox from moving its last fetch past invoices it never saw.
        var cif = Cif ?? throw new AnafException(NoCui);
        var certificate = Certificate() ?? throw new AnafException(Thumbprint == null ? NoCertificate : CertificateMissing);
        var client = Client(certificate);
        var days = (int)Math.Ceiling((Now - since).TotalDays) + 1;
        var list = await client.ListAsync(days, cif, "P", cancellationToken);
        if (list.Error != null)
            return list.NoMessages ? [] : throw new AnafException(list.Error);

        var known = (context.Company.IncomingEInvoices ?? []).Where(i => i.Country == EInvoiceCountry.Romania && i.SystemId != null)
            .Select(i => i.SystemId!).ToHashSet(StringComparer.Ordinal);
        var found = new List<IncomingEInvoice>();
        foreach (var message in list.Messages)
        {
            if (message.Type != AnafMessage.ReceivedInvoice || known.Contains(message.Id))
                continue;
            var download = await client.DownloadAsync(message.Id, cancellationToken);
            // A message that can't be downloaded now is listed again on the next fetch, since it was never added.
            if (download.Zip is { } zip)
                found.Add(Incoming(message, zip));
        }
        return found;
    }

    /// <summary>Checks a file with ANAF's public validator, or returns null when the validator can't be reached.</summary>
    internal static async Task<AnafValidation?> ValidateAsync(HttpClient http, EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        try
        {
            return await new AnafClient(http).ValidateAsync(submission.File.Content, IsCreditNote(submission), cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or AnafException || (ex is TaskCanceledException or TimeoutException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    internal static EInvoiceRouteResult Refused(AnafValidation check, string history) => new()
    {
        Status = EInvoiceStatus.Rejected,
        HistoryText = history,
        Problems = check.Messages.Count > 0 ? AnafMessages.Problems(check.Messages) : [Problem("ANAF", null, AnafMessages.GeneralMeaning, AnafMessages.RuleStep)]
    };

    private async Task<EInvoiceRouteResult> AnswerAsync(AnafClient client, bool accepted, string downloadId, CancellationToken cancellationToken)
    {
        var download = await client.DownloadAsync(downloadId, cancellationToken);
        var ids = new EInvoiceIdentifiers { AnafDownloadId = downloadId };
        if (download.Zip is not { } zip)
            return accepted
                ? new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = ids, HistoryText = AcceptedNoCopy }
                : new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Rejected, Ids = ids, HistoryText = RejectedByAnaf,
                    Problems = [Problem("ANAF", download.Error, AnafMessages.NoErrorFileMeaning, AnafMessages.NoErrorFileStep)]
                };

        var receipt = new EInvoiceReceipt { At = Now, Kind = "ZIP", FileName = downloadId + ".zip", Content = zip };
        if (accepted)
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Accepted, Ids = ids, Receipts = [receipt], HistoryText = AcceptedSigned };
        var errors = AnafZip.Errors(zip);
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            Ids = ids,
            Receipts = [receipt],
            HistoryText = RejectedByAnaf,
            Problems = errors.Count > 0 ? AnafMessages.Problems(errors) : [Problem("ANAF", null, AnafMessages.NoErrorFileMeaning, AnafMessages.NoErrorFileStep)]
        };
    }

    private IncomingEInvoice Incoming(AnafMessage message, byte[] zip)
    {
        EInvoiceDocument? document = null;
        try
        {
            if (AnafZip.Invoice(zip) != null)
                document = new AnafZipReader().Read(zip);
        }
        catch (Exception ex) when (ex is FormatException or System.Xml.XmlException or InvalidOperationException)
        {
            // An invoice Argo cannot read still arrives, marked for the business to look at.
        }

        return new IncomingEInvoice
        {
            Country = EInvoiceCountry.Romania,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = message.CreatedAt ?? Now,
            SupplierName = document?.Seller.Name ?? string.Empty,
            SupplierTaxId = Trimmed(document?.Seller.VatId) ?? Trimmed(document?.Seller.TaxRegistrationId) ?? Trimmed(document?.Seller.LegalRegistrationId?.Value),
            Number = document?.Number ?? message.Id,
            IssueDate = document == null || document.IssueDate == default ? null : document.IssueDate.ToDateTime(TimeOnly.MinValue),
            DueDate = document?.DueDate?.ToDateTime(TimeOnly.MinValue),
            Total = document == null ? 0m : document.Totals.Payable != 0 ? document.Totals.Payable : document.Totals.TaxInclusive,
            Currency = string.IsNullOrWhiteSpace(document?.Currency) ? "RON" : document.Currency,
            SystemId = message.Id,
            Format = document?.Source?.Format ?? EInvoiceSourceFormat.Ubl,
            Profile = document?.Source?.Profile ?? document?.Specification,
            FileName = message.Id + ".zip",
            File = zip,
            Status = document == null ? IncomingEInvoiceStatus.NeedsALook : IncomingEInvoiceStatus.New
        };
    }

    /// <summary>How long to wait before asking again: a minute at first, then less often, which keeps well under ANAF's 100 checks a day.</summary>
    private TimeSpan NextCheck(EInvoiceRecord record)
    {
        var waited = Now - (record.SentAt ?? Now);
        return waited < TimeSpan.FromMinutes(10) ? TimeSpan.FromMinutes(1)
            : waited < TimeSpan.FromHours(1) ? TimeSpan.FromMinutes(5)
            : TimeSpan.FromMinutes(30);
    }

    private string? Thumbprint => (context.Settings as RomaniaEInvoiceSettings)?.CertificateThumbprint is { Length: > 0 } thumbprint ? thumbprint : null;

    private X509Certificate2? Certificate() => Thumbprint is { } thumbprint ? certificates.Find(thumbprint) : null;

    private AnafClient Client(X509Certificate2 certificate) => new(connect(certificate, context), Environment);

    private static bool IsCreditNote(EInvoiceSubmission submission) => submission.Document.TypeCode.Trim() == EInvoiceTypeCodes.CreditNote;

    /// <summary>What went wrong with a call, or null when the error is not about reaching ANAF and should surface.</summary>
    private string? Reason(Exception ex, X509Certificate2 certificate, CancellationToken cancellationToken)
    {
        switch (ex)
        {
            case HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }:
                return Busy;
            case HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }:
                AnafCertificates.Forget(certificate.Thumbprint);
                return CertificateRefused;
            case HttpRequestException:
                AnafCertificates.Forget(certificate.Thumbprint);
                return CouldNotReach;
            case TaskCanceledException or TimeoutException when !cancellationToken.IsCancellationRequested:
                return CouldNotReach;
            case AnafException anaf:
                return anaf.Message;
            default:
                return null;
        }
    }

    private static EInvoiceConnectionResult Failed(string summary) => new() { Ok = false, Summary = summary, Environment = Environment };

    private static EInvoiceRouteResult Retry(string text) => new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = text, Error = text };

    private static EInvoiceProblem Problem(string code, string? systemText, string meaning, string step) => new()
    {
        Source = EInvoiceProblemSource.TaxSystem,
        Code = code,
        SystemText = systemText,
        Meaning = meaning,
        WhatToDo = [step]
    };

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
