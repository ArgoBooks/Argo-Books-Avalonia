using System.Net;
using System.Security.Cryptography;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>
/// Sends invoices to KSeF in an online session (sesja-interaktywna.md), asks for each one's status until KSeF numbers or refuses it,
/// downloads the UPO, and fetches the invoices the company received. When KSeF can't be reached the invoice is issued offline (Offline24).
/// </summary>
public sealed class KsefRoute : IEInvoiceRoute
{
    public const string UpoFollowUp = "upo";

    /// <summary>How many supplier invoices one fetch downloads, so a long gap is caught up over several hours within KSeF's download limit.</summary>
    public const int IncomingPerFetch = 50;

    private static readonly TimeSpan[] SignInWaits = [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4)];
    private static readonly TimeSpan[] StatusWaits = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3)];

    private readonly EInvoiceRouteContext _context;
    private readonly KsefClient _client;
    private readonly IReadOnlyList<TimeSpan> _signInWaits;
    private readonly IReadOnlyList<TimeSpan> _statusWaits;

    /// <param name="signInWaits">The pauses between sign-in status checks; tests pass none.</param>
    /// <param name="statusWaits">The pauses between invoice status checks right after sending; tests pass none.</param>
    public KsefRoute(EInvoiceRouteContext context, IReadOnlyList<TimeSpan>? signInWaits = null, IReadOnlyList<TimeSpan>? statusWaits = null)
    {
        _context = context;
        Target = KsefEnvironments.For(context.Settings.Environment, context.Settings as PolandEInvoiceSettings);
        _client = new KsefClient(context.Http, KsefEnvironments.ApiBase(Target));
        _signInWaits = signInWaits ?? SignInWaits;
        _statusWaits = statusWaits ?? StatusWaits;
    }

    /// <summary>The KSeF system this route talks to.</summary>
    public KsefSystem Target { get; }

    private PolandEInvoiceSettings? Poland => _context.Settings as PolandEInvoiceSettings;
    private EInvoiceCredentials Credentials => _context.Credentials;
    private DateTime Now => _context.Clock.GetUtcNow().UtcDateTime;

    /// <summary>The company's NIP from its home VAT registration.</summary>
    private string? CompanyNip => PolishNip.Clean(SalesTaxRegistrations.Of(_context.Company).FirstOrDefault(r => r.IsHome && !r.IsOss && !string.IsNullOrWhiteSpace(r.Number))?.Number);

    public async Task<EInvoiceConnectionResult> TestConnectionAsync(CancellationToken cancellationToken)
    {
        var environment = _context.Settings.Environment;
        if (CompanyNip is not { } nip || !PolishNip.IsValid(nip))
            return new EInvoiceConnectionResult { Ok = false, Summary = KsefProblems.NoNip, Environment = environment };
        try
        {
            await ConnectAsync(nip, fresh: true, cancellationToken);
        }
        catch (KsefSignInException ex)
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = ex.Meaning, Environment = environment };
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = KsefProblems.Unreachable, Environment = environment };
        }
        catch (KsefApiException ex)
        {
            return new EInvoiceConnectionResult { Ok = false, Summary = Meaning(ex), Environment = environment };
        }

        var certificate = KsefAuth.UsesCertificate(Credentials, Poland);
        DateTime? validUntil = certificate ? CertificateValidUntil() : KsefAuth.TokenValidUntil(Credentials.KsefToken);
        if (Poland is { } poland && !certificate)
            poland.TokenValidUntil = validUntil;
        _context.Settings.LastConnectedAt = Now;
        return new EInvoiceConnectionResult
        {
            Ok = true,
            Summary = certificate ? SignedInWithCertificate : SignedInWithToken,
            Environment = environment,
            ValidUntil = validUntil
        };
    }

    public async Task<EInvoiceRouteResult> SendAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.KsefReference != null && record.Ids.KsefSession != null)
            return await PollAsync(submission, cancellationToken);
        if (PolishNip.Clean(submission.Document.Seller.VatId) is not { } nip)
            return SettingsRetry(KsefProblems.NoNip);

        var offline = record.Offline || submission.Document.IssueDate < PolishToday();
        string session, reference;
        try
        {
            (session, reference) = await UploadAsync(nip, submission.File.Content, offline, cancellationToken);
        }
        catch (KsefSignInException ex)
        {
            return SettingsRetry(ex.Meaning, ex.SystemText);
        }
        catch (KsefApiException ex) when (ex.Status == HttpStatusCode.Forbidden)
        {
            return SettingsRetry(KsefProblems.NoPermission, ex.Message);
        }
        catch (KsefApiException ex) when (ex.Status == HttpStatusCode.TooManyRequests)
        {
            return SettingsRetry(KsefProblems.TooManyRequests, ex.Message);
        }
        catch (KsefApiException ex) when (ex.Status == HttpStatusCode.BadRequest && !ex.Has(21173) && !ex.Has(21180) && !ex.Has(21184) && !ex.Has(21470))
        {
            return Refused(ex);
        }
        catch (Exception ex) when (Unreachable(ex, cancellationToken))
        {
            return GoOffline(submission, nip, ex);
        }

        // The upload went through, so its reference is kept on the record at once and nothing below may send the file again.
        record.Ids.KsefSession = session;
        record.Ids.KsefReference = reference;
        var ids = new EInvoiceIdentifiers { KsefSession = session, KsefReference = reference };
        try
        {
            for (var attempt = 0; attempt <= _statusWaits.Count; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(_statusWaits[attempt - 1], cancellationToken);
                var answer = await StatusAsync(submission, nip, cancellationToken);
                if (answer.Status != EInvoiceStatus.Sending || attempt == _statusWaits.Count)
                    return answer.Status == EInvoiceStatus.Sending ? Waiting(ids, record, SentToKsef) : answer;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return Waiting(ids, record, SentToKsef, ex.Message);
        }
        return Waiting(ids, record, SentToKsef);
    }

    public async Task<EInvoiceRouteResult> PollAsync(EInvoiceSubmission submission, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (record.Ids.KsefReference == null || record.Ids.KsefSession == null)
            return await SendAsync(submission, cancellationToken);
        if (PolishNip.Clean(submission.Document.Seller.VatId) is not { } nip)
            return SettingsRetry(KsefProblems.NoNip);
        try
        {
            var answer = await StatusAsync(submission, nip, cancellationToken);
            return answer.Status == EInvoiceStatus.Sending ? Waiting(null, record, null) : answer;
        }
        catch (KsefSignInException ex)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, TryAgain = true, HistoryText = ex.Meaning, Error = ex.SystemText };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, TryAgain = true, HistoryText = StillChecking, Error = ex.Message };
        }
    }

    public async Task<EInvoiceRouteResult> FollowUpAsync(EInvoiceSubmission submission, string followUp, CancellationToken cancellationToken)
    {
        var record = submission.Record;
        if (followUp != UpoFollowUp || record.Ids.KsefNumber is not { } number || record.Ids.KsefSession is not { } session
            || PolishNip.Clean(submission.Document.Seller.VatId) is not { } nip)
            return new EInvoiceRouteResult { Status = record.Status };
        if (record.Receipts.Any(r => r.Kind == "UPO"))
            return new EInvoiceRouteResult { Status = record.Status };
        try
        {
            var access = await ConnectAsync(nip, fresh: false, cancellationToken);
            var upo = await WithFreshTokenAsync(nip, access, token => _client.UpoAsync(token, session, number, cancellationToken), cancellationToken);
            record.Receipts.Add(new EInvoiceReceipt { At = Now, Kind = "UPO", FileName = "UPO-" + number + ".xml", Content = upo });
            return new EInvoiceRouteResult { Status = record.Status, HistoryText = UpoDownloaded };
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new EInvoiceRouteResult { Status = record.Status, TryAgain = true, HistoryText = UpoNotReady, Error = ex.Message };
        }
    }

    public async Task<IReadOnlyList<IncomingEInvoice>> FetchIncomingAsync(DateTime since, CancellationToken cancellationToken)
    {
        if (CompanyNip is not { } nip)
            return [];
        var access = await ConnectAsync(nip, fresh: false, cancellationToken);
        var now = Now;
        var from = Poland?.IncomingFrom ?? since;
        var to = from.AddDays(90) < now ? from.AddDays(90) : now;
        var found = new List<IncomingEInvoice>();
        var offset = 0;
        DateTime? reached = null;
        var reader = new Fa3Reader();

        while (true)
        {
            KsefMetadataPage page;
            try
            {
                page = await WithFreshTokenAsync(nip, access, token => _client.ReceivedAsync(token, from, to, offset, 100, cancellationToken), cancellationToken);
            }
            catch (KsefApiException ex) when (ex.Has(21183))
            {
                return found;
            }
            foreach (var metadata in page.Invoices)
            {
                if (found.Count >= IncomingPerFetch)
                {
                    Continue(metadata.PermanentStorageDate ?? reached ?? from);
                    return found;
                }
                byte[] file;
                try
                {
                    file = await WithFreshTokenAsync(nip, access, token => _client.DownloadInvoiceAsync(token, metadata.KsefNumber, cancellationToken), cancellationToken);
                }
                catch (KsefApiException ex) when (ex.Has(21165) || ex.Transient)
                {
                    Continue(metadata.PermanentStorageDate ?? reached ?? from);
                    return found;
                }
                found.Add(Incoming(metadata, file, reader));
                reached = metadata.PermanentStorageDate ?? reached;
            }

            if (!page.HasMore)
            {
                Continue(to == now ? page.HighWaterMark ?? to : to);
                return found;
            }
            if (page.IsTruncated && reached is { } last)
            {
                from = last;
                offset = 0;
            }
            else
            {
                offset += 100;
            }
        }
    }

    private void Continue(DateTime from)
    {
        if (Poland is { } poland)
            poland.IncomingFrom = from;
    }

    private IncomingEInvoice Incoming(KsefInvoiceMetadata metadata, byte[] file, Fa3Reader reader)
    {
        var incoming = new IncomingEInvoice
        {
            Country = EInvoiceCountry.Poland,
            Source = IncomingEInvoiceSource.TaxSystem,
            ReceivedAt = metadata.PermanentStorageDate ?? Now,
            SupplierName = metadata.SellerName ?? string.Empty,
            SupplierTaxId = metadata.SellerNip == null ? null : "PL" + metadata.SellerNip,
            Number = metadata.InvoiceNumber,
            IssueDate = metadata.IssueDate?.ToDateTime(TimeOnly.MinValue),
            Total = metadata.GrossAmount,
            Currency = metadata.Currency,
            SystemId = metadata.KsefNumber,
            Format = EInvoiceSourceFormat.KsefFa3,
            Profile = metadata.FormCode,
            FileName = metadata.KsefNumber + ".xml",
            File = file,
            Status = IncomingEInvoiceStatus.New
        };
        if (!reader.CanRead(file, incoming.FileName))
        {
            incoming.Status = IncomingEInvoiceStatus.NeedsALook;
            incoming.Note = UnreadableIncoming;
            return incoming;
        }
        try
        {
            var document = reader.Read(file);
            (document.Country.Poland ??= new EInvoicePolandData()).KsefNumber = metadata.KsefNumber;
            incoming.DueDate = document.DueDate?.ToDateTime(TimeOnly.MinValue);
            if (string.IsNullOrWhiteSpace(incoming.SupplierName))
                incoming.SupplierName = document.Seller.Name;
        }
        catch (Exception ex) when (ex is FormatException or System.Xml.XmlException)
        {
            incoming.Status = IncomingEInvoiceStatus.NeedsALook;
            incoming.Note = UnreadableIncoming;
        }
        return incoming;
    }

    /// <summary>Uploads the file in the open session, opening a new one when KSeF says the old one has ended.</summary>
    private async Task<(string Session, string Reference)> UploadAsync(string nip, byte[] file, bool offline, CancellationToken ct)
    {
        var connection = Connection(nip);
        var access = await ConnectAsync(nip, fresh: false, ct);
        for (var attempt = 0; ; attempt++)
        {
            var signInAgain = false;
            await connection.Gate.WaitAsync(ct);
            try
            {
                if (connection.Session == null || connection.SessionValidUntil <= Now.AddMinutes(5))
                    await OpenSessionAsync(connection, access, ct);
                var encrypted = KsefCrypto.EncryptInvoice(file, connection.Key!, connection.Iv!);
                var reference = await _client.SendInvoiceAsync(access, connection.Session!, file, encrypted, offline, ct);
                return (connection.Session!, reference);
            }
            catch (KsefApiException ex) when (attempt == 0 && (ex.Has(21173) || ex.Has(21180) || ex.Has(21184) || ex.Has(21155) || ex.Has(21470)))
            {
                connection.DropSession();
                if (ex.Has(21470))
                    connection.Keys = null;
            }
            catch (KsefApiException ex) when (attempt == 0 && ex.Status == HttpStatusCode.Unauthorized)
            {
                connection.Access = null;
                connection.DropSession();
                signInAgain = true;
            }
            finally
            {
                connection.Gate.Release();
            }
            if (signInAgain)
                access = await ConnectAsync(nip, fresh: true, ct);
        }
    }

    private async Task OpenSessionAsync(KsefConnection connection, string access, CancellationToken ct)
    {
        var key = await KsefAuth.PublicKeyAsync(_client, connection, "SymmetricKeyEncryption", _context.Clock, ct);
        var aes = RandomNumberGenerator.GetBytes(32);
        var iv = RandomNumberGenerator.GetBytes(16);
        var (session, validUntil) = await _client.OpenSessionAsync(access, KsefCrypto.EncryptForKsef(aes, key.Certificate), iv, key.PublicKeyId, ct);
        (connection.Session, connection.SessionValidUntil, connection.Key, connection.Iv) = (session, validUntil, aes, iv);
    }

    /// <summary>Asks for the invoice's status and turns KSeF's code into the record's next state.</summary>
    private async Task<EInvoiceRouteResult> StatusAsync(EInvoiceSubmission submission, string nip, CancellationToken ct)
    {
        var record = submission.Record;
        var session = record.Ids.KsefSession!;
        var access = await ConnectAsync(nip, fresh: false, ct);
        var status = await WithFreshTokenAsync(nip, access, token => _client.InvoiceStatusAsync(token, session, record.Ids.KsefReference!, ct), ct);
        var code = status.Status.Code;
        switch (code)
        {
            case 100 or 150:
                return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending };
            case 200:
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Accepted,
                    HistoryText = AcceptedText,
                    Ids = new EInvoiceIdentifiers { KsefNumber = status.KsefNumber, KsefAcquiredAt = status.AcquisitionDate },
                    FollowUps = [UpoFollowUp]
                };
            case 440:
                return await DuplicateAsync(submission, nip, status.Status, ct);
            case 405 or 435 or 500 or 550:
                record.Ids.KsefReference = null;
                record.Ids.KsefSession = null;
                Connection(nip).DropSession();
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = SendingAgain,
                    Error = KsefProblems.SystemText(status.Status.Description, status.Status.Details)
                };
            default:
                return new EInvoiceRouteResult
                {
                    Status = EInvoiceStatus.Rejected,
                    HistoryText = RejectedText,
                    Problems = [KsefProblems.ForInvoiceStatus(code, status.Status.Description, status.Status.Details)]
                };
        }
    }

    /// <summary>KSeF already has an invoice with this number: it is this one when the stored file is the same, which happens when an answer was lost.</summary>
    private async Task<EInvoiceRouteResult> DuplicateAsync(EInvoiceSubmission submission, string nip, KsefStatusInfo status, CancellationToken ct)
    {
        var original = status.Extensions?["originalKsefNumber"]?.GetValue<string>();
        var originalSession = status.Extensions?["originalSessionReferenceNumber"]?.GetValue<string>();
        if (original != null && submission.Record.File is { } ours)
        {
            try
            {
                var access = await ConnectAsync(nip, fresh: false, ct);
                var theirs = await WithFreshTokenAsync(nip, access, token => _client.DownloadInvoiceAsync(token, original, ct), ct);
                if (CryptographicOperations.FixedTimeEquals(SHA256.HashData(theirs), SHA256.HashData(ours)))
                    return new EInvoiceRouteResult
                    {
                        Status = EInvoiceStatus.Accepted,
                        HistoryText = AcceptedText,
                        Ids = new EInvoiceIdentifiers { KsefNumber = original, KsefSession = originalSession },
                        FollowUps = originalSession == null ? [] : [UpoFollowUp]
                    };
            }
            catch (KsefApiException)
            {
            }
        }
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            HistoryText = RejectedText,
            Problems = [KsefProblems.ForInvoiceStatus(440, status.Description, status.Details)]
        };
    }

    /// <summary>The access token, signing in again or refreshing when the one held has run out.</summary>
    private async Task<string> ConnectAsync(string nip, bool fresh, CancellationToken ct)
    {
        var connection = Connection(nip);
        await connection.Gate.WaitAsync(ct);
        try
        {
            var now = Now;
            if (!fresh && connection.Access is { } held && held.ValidUntil > now.AddMinutes(1))
                return held.Token;
            if (!fresh && connection.Refresh is { } refresh && refresh.ValidUntil > now.AddMinutes(1))
            {
                try
                {
                    connection.Access = await _client.RefreshAsync(refresh.Token, ct);
                    return connection.Access.Token;
                }
                catch (KsefApiException ex) when (ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
                {
                    connection.Refresh = null;
                }
            }
            KsefTokenInfo access, refreshToken;
            try
            {
                (access, refreshToken) = await KsefAuth.SignInAsync(_client, connection, Credentials, Poland, nip, _context.Clock, _signInWaits, ct);
            }
            catch (KsefApiException ex) when (!ex.Transient)
            {
                throw new KsefSignInException((int)ex.Status, Meaning(ex), ex.Message);
            }
            catch (CryptographicException ex)
            {
                throw new KsefSignInException(0, KsefProblems.CertificateUnreadable, ex.Message);
            }
            (connection.Access, connection.Refresh) = (access, refreshToken);
            connection.DropSession();
            return access.Token;
        }
        finally
        {
            connection.Gate.Release();
        }
    }

    /// <summary>Makes a call with the access token, signing in once more if KSeF says the token is no longer valid.</summary>
    private async Task<T> WithFreshTokenAsync<T>(string nip, string access, Func<string, Task<T>> call, CancellationToken ct)
    {
        try
        {
            return await call(access);
        }
        catch (KsefApiException ex) when (ex.Status == HttpStatusCode.Unauthorized)
        {
            Connection(nip).Access = null;
            return await call(await ConnectAsync(nip, fresh: true, ct));
        }
    }

    private KsefConnection Connection(string nip) =>
        KsefConnection.For(_context.Http, $"{Target}|{nip}|{KsefAuth.Fingerprint(Credentials, Poland)}");

    /// <summary>KSeF can't be reached, so the invoice is issued offline and must reach KSeF by the end of the next working day.</summary>
    private EInvoiceRouteResult GoOffline(EInvoiceSubmission submission, string nip, Exception ex)
    {
        var record = submission.Record;
        var first = !record.Offline;
        if (first)
        {
            record.Offline = true;
            record.Deadline ??= EInvoiceDeadlines.ToSend(EInvoiceCountry.Poland, submission.Document.IssueDate.ToDateTime(TimeOnly.MinValue), offline: true);
            if (record.Ids.FileHash is { } hash)
                record.Ids.QrUrl2 = PolandModule.OfflineQr(Credentials, Target, nip, hash);
        }
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.WaitingToSend,
            TryAgain = true,
            HistoryText = first ? EInvoiceResults.IssuedOffline : EInvoiceResults.CouldNotReach,
            Error = ex.Message
        };
    }

    private static EInvoiceRouteResult SettingsRetry(string meaning, string? error = null) =>
        new() { Status = EInvoiceStatus.WaitingToSend, TryAgain = true, HistoryText = meaning, Error = error ?? meaning };

    private static EInvoiceRouteResult Refused(KsefApiException ex)
    {
        var first = ex.Errors.FirstOrDefault();
        return new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Rejected,
            HistoryText = RejectedText,
            Problems =
            [
                new EInvoiceProblem
                {
                    Source = EInvoiceProblemSource.TaxSystem,
                    Code = "KSeF " + (first?.Code ?? (int)ex.Status).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    SystemText = first == null ? ex.Message : KsefProblems.SystemText(first.Description, first.Details),
                    Meaning = Meaning(ex),
                    WhatToDo = [KsefProblems.StatusOtherStep]
                }
            ]
        };
    }

    private static string Meaning(KsefApiException ex) =>
        ex.Errors.Select(e => KsefProblems.ForException(e.Code)).FirstOrDefault(m => m != null)
        ?? ex.Status switch
        {
            HttpStatusCode.Forbidden => KsefProblems.NoPermission,
            HttpStatusCode.TooManyRequests => KsefProblems.TooManyRequests,
            _ => KsefProblems.StatusOther
        };

    /// <summary>Still waiting: asks again sooner just after sending and less often as time goes on.</summary>
    private EInvoiceRouteResult Waiting(EInvoiceIdentifiers? ids, EInvoiceRecord record, string? history, string? error = null)
    {
        var waited = record.SentAt is { } sent ? Now - sent : TimeSpan.Zero;
        var next = waited < TimeSpan.FromMinutes(2) ? TimeSpan.FromSeconds(15) : waited < TimeSpan.FromMinutes(30) ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(10);
        return new EInvoiceRouteResult { Status = EInvoiceStatus.Sending, Ids = ids, CheckAgainAfter = next, HistoryText = history ?? StillProcessing, Error = error };
    }

    private static bool Unreachable(Exception ex, CancellationToken ct) => ex switch
    {
        HttpRequestException => true,
        TaskCanceledException or TimeoutException => !ct.IsCancellationRequested,
        KsefApiException api => api.Transient && api.Status != HttpStatusCode.TooManyRequests,
        _ => false
    };

    private DateOnly PolishToday()
    {
        var now = _context.Clock.GetUtcNow();
        try
        {
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw")).DateTime);
        }
        catch (TimeZoneNotFoundException)
        {
            return DateOnly.FromDateTime(now.UtcDateTime.AddHours(1));
        }
    }

    private DateTime? CertificateValidUntil()
    {
        try
        {
            using var certificate = KsefAuth.Certificate(Credentials, Poland);
            return certificate?.NotAfter.ToUniversalTime();
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // The history and summary texts are constants because the windows translate them when they show them, and the translation tool reads constants.
    public const string SignedInWithToken = "Signed in to KSeF with your KSeF token.";
    public const string SignedInWithCertificate = "Signed in to KSeF with your certificate.";
    public const string SentToKsef = "Sent to KSeF, waiting for its number";
    public const string StillProcessing = "KSeF is still checking the invoice";
    public const string StillChecking = "Couldn't reach KSeF to check the invoice, trying again soon";
    public const string AcceptedText = "Accepted by KSeF and numbered";
    public const string RejectedText = "Rejected by KSeF";
    public const string SendingAgain = "KSeF cancelled the upload, sending it again";
    public const string UpoDownloaded = "UPO downloaded";
    public const string UpoNotReady = "UPO not ready yet, trying again soon";
    public const string UnreadableIncoming = "KSeF sent this invoice in a layout Argo Books can't read yet. Open the file to see it.";
}
