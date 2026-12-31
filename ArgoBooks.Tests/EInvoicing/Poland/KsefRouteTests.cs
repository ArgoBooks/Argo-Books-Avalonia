using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>The KSeF route against a stand-in KSeF that answers with the documented samples for every status and error code.</summary>
public sealed class KsefRouteTests : IDisposable
{
    private const string Token = "20270101-EC-1A2B3C4D5E-6F7A8B9C0D-1E|nip-1234563218|exp-20281231|0f1e2d3c4b5a69788796a5b4c3d2e1f0";

    private readonly FakeKsef _ksef = new();
    private readonly HttpClient _http;
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 3, 10, 9, 0, 0, TimeSpan.Zero));
    private readonly CompanyData _data;
    private readonly Invoice _invoice;

    public KsefRouteTests()
    {
        _http = new HttpClient(_ksef);
        (_data, _invoice) = PolandTestData.Company();
        _data.Settings.EInvoicing!.Credentials.KsefToken = Token;
    }

    public void Dispose()
    {
        _http.Dispose();
        _ksef.Dispose();
    }

    private PolandEInvoiceSettings Settings => PolandTestData.Settings(_data);

    private KsefRoute Route(IReadOnlyList<TimeSpan>? signInWaits = null) =>
        new(EInvoiceRouteContext.For(_data, EInvoiceCountry.Poland, _http, _clock), signInWaits ?? [], []);

    private EInvoiceSubmission Submission(Invoice? invoice = null)
    {
        invoice ??= _invoice;
        var document = PolandTestData.Document(_data, invoice);
        var now = _clock.GetUtcNow().UtcDateTime;
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Poland, Format = EInvoiceFormat.KsefFa3, Environment = EInvoiceEnvironment.Test,
            Status = EInvoiceStatus.Sending, IssuedAt = now, SentAt = now
        };
        var file = new PolandModule().Write(_data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        return new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document, File = file };
    }

    private Invoice Another(string number, DateTime? issued = null)
    {
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = "CUS-1", IssueDate = issued ?? _invoice.IssueDate, DueDate = _invoice.DueDate,
            OriginalCurrency = "PLN", LineItems = [new LineItem { Description = "Usługa", Quantity = 1, UnitPrice = 100m, TaxCodeId = "PL:standard" }]
        };
        _data.Invoices.Add(invoice);
        return invoice;
    }

    [Fact]
    public async Task Send_SignsInWithTheEncryptedTokenAndKsefNumbersTheInvoice()
    {
        var submission = Submission();

        var result = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(KsefRoute.AcceptedText, result.HistoryText);
        Assert.Equal(FakeKsef.KsefNumber, result.Ids!.KsefNumber);
        Assert.Equal(new DateTime(2027, 3, 10, 9, 0, 5, 123, DateTimeKind.Utc), result.Ids.KsefAcquiredAt);
        Assert.Equal([KsefRoute.UpoFollowUp], result.FollowUps);
        Assert.Equal(FakeKsef.SessionRef, submission.Record.Ids.KsefSession);
        Assert.Equal(FakeKsef.InvoiceRef, submission.Record.Ids.KsefReference);

        var signIn = _ksef.To("POST", "auth/ksef-token").Single();
        Assert.Equal(Token + "|1804669200000", _ksef.DecryptedToken(signIn));
        Assert.Equal(PolandTestData.SellerNip, signIn.Json!["contextIdentifier"]!["value"]!.GetValue<string>());
        Assert.Equal("Nip", signIn.Json!["contextIdentifier"]!["type"]!.GetValue<string>());
        Assert.Equal("key-1", signIn.Json!["publicKeyId"]!.GetValue<string>());
        Assert.Equal(FakeKsef.AuthToken, _ksef.To("GET", "auth/rev2/*").Single().Bearer);
        Assert.Equal(FakeKsef.AuthToken, _ksef.To("POST", "auth/token/redeem").Single().Bearer);

        var open = _ksef.To("POST", "sessions/online").Single();
        Assert.Equal(FakeKsef.AccessToken, open.Bearer);
        Assert.Equal("FA (3)", open.Json!["formCode"]!["systemCode"]!.GetValue<string>());
        Assert.Equal("1-0E", open.Json!["formCode"]!["schemaVersion"]!.GetValue<string>());
        Assert.Equal("key-2", open.Json!["encryption"]!["publicKeyId"]!.GetValue<string>());

        var send = _ksef.To("POST", "sessions/online/*/invoices").Single();
        Assert.Equal(submission.File.Content, _ksef.DecryptedInvoice(send));
        Assert.Equal(KsefQr.FileHash(submission.File.Content), send.Json!["invoiceHash"]!.GetValue<string>());
        Assert.Equal(submission.File.Content.Length, send.Json!["invoiceSize"]!.GetValue<int>());
        Assert.False(send.Json!["offlineMode"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(EInvoiceEnvironment.Test, false, "api-test.ksef.mf.gov.pl")]
    [InlineData(EInvoiceEnvironment.Test, true, "api-demo.ksef.mf.gov.pl")]
    [InlineData(EInvoiceEnvironment.Production, false, "api.ksef.mf.gov.pl")]
    public async Task Route_TalksOnlyToTheChosenKsefSystem(EInvoiceEnvironment environment, bool useDemo, string host)
    {
        var hosts = new List<string>();
        using var http = new HttpClient(new HostRecorder(hosts, _ksef), disposeHandler: false);
        Settings.Environment = environment;
        Settings.UseDemo = useDemo;
        var route = new KsefRoute(EInvoiceRouteContext.For(_data, EInvoiceCountry.Poland, http, _clock), [], []);

        await route.TestConnectionAsync(CancellationToken.None);

        Assert.NotEmpty(hosts);
        Assert.All(hosts, h => Assert.Equal(host, h));
    }

    private sealed class HostRecorder(List<string> hosts, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            hosts.Add(request.RequestUri!.Host);
            return base.SendAsync(request, cancellationToken);
        }
    }

    [Fact]
    public async Task Send_KeepsTheSessionAndSignInForTheNextInvoice()
    {
        var route = Route();
        await route.SendAsync(Submission(), CancellationToken.None);
        var second = await Route().SendAsync(Submission(Another("FV/2027/03/13")), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, second.Status);
        Assert.Single(_ksef.To("POST", "auth/challenge"));
        Assert.Single(_ksef.To("POST", "sessions/online"));
        Assert.Equal(2, _ksef.To("POST", "sessions/online/*/invoices").Count());
    }

    [Theory]
    [InlineData(415, null, KsefProblems.Auth415)]
    [InlineData(425, null, KsefProblems.Auth425)]
    [InlineData(450, "Token unieważniony", KsefProblems.Auth450Revoked)]
    [InlineData(450, "Token poza okresem ważności", KsefProblems.Auth450Expired)]
    [InlineData(450, "Token nieaktywny", KsefProblems.Auth450Expired)]
    [InlineData(450, "Token nie może być użyty w kontekście 1234563218", KsefProblems.Auth450Context)]
    [InlineData(450, "Nieprawidłowy token", KsefProblems.Auth450)]
    [InlineData(460, "Certyfikat unieważniony", KsefProblems.Auth460)]
    [InlineData(470, null, KsefProblems.Auth470)]
    [InlineData(480, null, KsefProblems.Auth480)]
    [InlineData(500, "Nieznany błąd", KsefProblems.AuthOther)]
    [InlineData(550, null, KsefProblems.AuthOther)]
    public async Task SignInStatus_IsExplainedInPlainWords(int code, string? detail, string meaning)
    {
        _ksef.On("GET", "auth/rev2/*", FakeKsef.AuthStatus(code, "Uwierzytelnianie zakończone niepowodzeniem", detail == null ? [] : [detail]));

        var connection = await Route().TestConnectionAsync(CancellationToken.None);
        var send = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.False(connection.Ok);
        Assert.Equal(meaning, connection.Summary);
        Assert.Equal(EInvoiceStatus.WaitingToSend, send.Status);
        Assert.True(send.TryAgain);
        Assert.Equal(meaning, send.HistoryText);
        Assert.Empty(_ksef.To("POST", "sessions/online/*/invoices"));
    }

    [Fact]
    public async Task SignIn_WaitsWhileKsefIsStillChecking()
    {
        _ksef.On("GET", "auth/rev2/*", FakeKsef.AuthStatus(100, "Uwierzytelnianie w toku"), FakeKsef.AuthStatus(100, "Uwierzytelnianie w toku"), FakeKsef.AuthStatus(200, "Sukces"));

        var connection = await Route([TimeSpan.Zero, TimeSpan.Zero]).TestConnectionAsync(CancellationToken.None);

        Assert.True(connection.Ok);
        Assert.Equal(3, _ksef.To("GET", "auth/rev2/*").Count());
    }

    [Fact]
    public async Task SignIn_GivesUpWhenKsefNeverFinishes()
    {
        _ksef.On("GET", "auth/rev2/*", FakeKsef.AuthStatus(100, "Uwierzytelnianie w toku"));

        var connection = await Route([TimeSpan.Zero]).TestConnectionAsync(CancellationToken.None);

        Assert.False(connection.Ok);
        Assert.Equal(KsefProblems.AuthOther, connection.Summary);
    }

    public static TheoryData<int> SignInErrorCodes() =>
        [21001, 21111, 21115, 21117, 21155, 21164, 21165, 21166, 21167, 21173, 21180, 21184, 21217, 21301, 21304, 21308, 21401, 21402, 21403, 21405, 21406, 21470, 9101, 9102, 9103, 9105];

    [Theory]
    [MemberData(nameof(SignInErrorCodes))]
    public async Task SignInError_IsExplainedAndNeverRejectsTheInvoice(int code)
    {
        _ksef.On("POST", "auth/ksef-token", FakeKsef.Error(HttpStatusCode.BadRequest, code, "Błąd", "Szczegóły błędu"));

        var connection = await Route().TestConnectionAsync(CancellationToken.None);
        var send = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(KsefProblems.ForException(code), connection.Summary);
        Assert.NotNull(connection.Summary);
        Assert.Equal(EInvoiceStatus.WaitingToSend, send.Status);
        Assert.True(send.TryAgain);
        Assert.Contains("Szczegóły błędu", send.Error);
    }

    [Theory]
    [InlineData(21001, false)]
    [InlineData(21402, false)]
    [InlineData(21403, true)]
    [InlineData(21405, true)]
    [InlineData(21999, false)]
    public async Task UploadError_RejectsTheInvoiceWithKsefsWords(int code, bool legacy)
    {
        var error = legacy
            ? FakeKsef.LegacyError(HttpStatusCode.BadRequest, code, "Błąd walidacji", "Pole P_2 jest nieprawidłowe")
            : FakeKsef.Error(HttpStatusCode.BadRequest, code, "Błąd walidacji", "Pole P_2 jest nieprawidłowe");
        _ksef.On("POST", "sessions/online/*/invoices", error);

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal("KSeF " + code, problem.Code);
        Assert.Equal(KsefProblems.ForException(code) ?? KsefProblems.StatusOther, problem.Meaning);
        Assert.Equal("Błąd walidacji Pole P_2 jest nieprawidłowe", problem.SystemText);
        Assert.Equal(EInvoiceProblemSource.TaxSystem, problem.Source);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, KsefProblems.NoPermission)]
    [InlineData(HttpStatusCode.TooManyRequests, KsefProblems.TooManyRequests)]
    public async Task UploadRefusedForNow_TriesAgain(HttpStatusCode status, string meaning)
    {
        _ksef.On("POST", "sessions/online/*/invoices", FakeKsef.Error(status, 0, "Odmowa"));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.WaitingToSend, result.Status);
        Assert.True(result.TryAgain);
        Assert.Equal(meaning, result.HistoryText);
    }

    [Theory]
    [InlineData(21173)]
    [InlineData(21180)]
    [InlineData(21184)]
    [InlineData(21155)]
    [InlineData(21470)]
    public async Task EndedSession_IsReplacedAndTheInvoiceSentOnce(int code)
    {
        _ksef.On("POST", "sessions/online/*/invoices", FakeKsef.Error(HttpStatusCode.BadRequest, code, "Sesja zamknięta"), FakeKsef.Ok(new { referenceNumber = FakeKsef.InvoiceRef }, HttpStatusCode.Accepted));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(2, _ksef.To("POST", "sessions/online").Count());
        Assert.Equal(code == 21470 ? 2 : 1, _ksef.To("GET", "security/public-key-certificates").Count());
    }

    [Fact]
    public async Task ExpiringAccessToken_IsRefreshed()
    {
        _ksef.On("POST", "auth/token/redeem", FakeKsef.Ok(new
        {
            accessToken = new { token = FakeKsef.AccessToken, validUntil = "2027-03-10T09:00:30Z" },
            refreshToken = new { token = FakeKsef.RefreshToken, validUntil = "2027-03-17T09:00:00Z" }
        }));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(FakeKsef.RefreshToken, _ksef.To("POST", "auth/token/refresh").First().Bearer);
        Assert.Equal("access-2", _ksef.To("GET", "sessions/*/invoices/*").Single().Bearer);
        Assert.Single(_ksef.To("POST", "auth/challenge"));
    }

    [Fact]
    public async Task RefusedAccessToken_SignsInAgain()
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.Error(HttpStatusCode.Unauthorized, 0, "Unauthorized"), FakeKsef.InvoiceStatus(200, "Sukces", ksefNumber: FakeKsef.KsefNumber));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(2, _ksef.To("POST", "auth/challenge").Count());
        Assert.Single(_ksef.To("POST", "sessions/online/*/invoices"));
    }

    [Fact]
    public async Task RefusedAccessTokenOnUpload_SignsInAgainAndSendsOnce()
    {
        _ksef.On("POST", "sessions/online/*/invoices", FakeKsef.Error(HttpStatusCode.Unauthorized, 0, "Unauthorized"), FakeKsef.Ok(new { referenceNumber = FakeKsef.InvoiceRef }, HttpStatusCode.Accepted));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(2, _ksef.To("POST", "auth/challenge").Count());
        Assert.Equal(2, _ksef.To("POST", "sessions/online").Count());
    }

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    public async Task StillProcessing_WaitsAndKeepsTheReference(int code)
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(code, "Przetwarzanie"));
        var submission = Submission();

        var sent = await Route().SendAsync(submission, CancellationToken.None);
        var polled = await Route().PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, sent.Status);
        Assert.Equal(KsefRoute.SentToKsef, sent.HistoryText);
        Assert.Equal(TimeSpan.FromSeconds(15), sent.CheckAgainAfter);
        Assert.Equal(FakeKsef.InvoiceRef, sent.Ids!.KsefReference);
        Assert.Equal(EInvoiceStatus.Sending, polled.Status);
        Assert.Equal(KsefRoute.StillProcessing, polled.HistoryText);
        Assert.Single(_ksef.To("POST", "sessions/online/*/invoices"));
    }

    [Fact]
    public async Task LongWait_ChecksLessOften()
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(150, "Przetwarzanie"));
        var submission = Submission();
        await Route().SendAsync(submission, CancellationToken.None);

        _clock.Advance(TimeSpan.FromMinutes(10));
        var later = await Route().PollAsync(submission, CancellationToken.None);
        _clock.Advance(TimeSpan.FromHours(1));
        var muchLater = await Route().PollAsync(submission, CancellationToken.None);

        Assert.Equal(TimeSpan.FromMinutes(1), later.CheckAgainAfter);
        Assert.Equal(TimeSpan.FromMinutes(10), muchLater.CheckAgainAfter);
    }

    [Theory]
    [InlineData(405)]
    [InlineData(435)]
    [InlineData(500)]
    [InlineData(550)]
    public async Task CancelledOrFailedProcessing_SendsAgain(int code)
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(code, "Błąd przetwarzania", ["Spróbuj ponownie"]));
        var submission = Submission();

        var result = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.WaitingToSend, result.Status);
        Assert.True(result.TryAgain);
        Assert.Equal(KsefRoute.SendingAgain, result.HistoryText);
        Assert.Null(submission.Record.Ids.KsefReference);
        Assert.Null(submission.Record.Ids.KsefSession);
        Assert.Equal("Błąd przetwarzania Spróbuj ponownie", result.Error);
    }

    [Theory]
    [InlineData(410, KsefProblems.Status410)]
    [InlineData(415, KsefProblems.Status415)]
    [InlineData(430, KsefProblems.Status430)]
    [InlineData(450, KsefProblems.Status450)]
    [InlineData(499, KsefProblems.StatusOther)]
    public async Task RefusedInvoice_IsRejectedWithAPlainExplanation(int code, string meaning)
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(code, "Błąd weryfikacji semantyki dokumentu faktury", ["Data wystawienia P_1 jest z przyszłości"]));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(KsefRoute.RejectedText, result.HistoryText);
        var problem = Assert.Single(result.Problems);
        Assert.Equal("KSeF " + code, problem.Code);
        Assert.Equal(meaning, problem.Meaning);
        Assert.Equal("Błąd weryfikacji semantyki dokumentu faktury Data wystawienia P_1 jest z przyszłości", problem.SystemText);
        Assert.NotEmpty(problem.WhatToDo);
    }

    [Fact]
    public async Task Duplicate_OfTheSameFile_IsTheInvoiceKsefAlreadyNumbered()
    {
        var submission = Submission();
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(440, "Duplikat faktury", ["Faktura o numerze FV/2027/03/12 już istnieje"],
            extensions: new { originalKsefNumber = "1234563218-20270309-010000ABCDEF-12", originalSessionReferenceNumber = "20270309-SO-0000000000-0000000000-00" }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes(submission.File.Content));

        var result = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal("1234563218-20270309-010000ABCDEF-12", result.Ids!.KsefNumber);
        Assert.Equal("20270309-SO-0000000000-0000000000-00", result.Ids.KsefSession);
        Assert.Equal([KsefRoute.UpoFollowUp], result.FollowUps);
    }

    [Fact]
    public async Task Duplicate_OfADifferentInvoice_IsRejected()
    {
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(440, "Duplikat faktury", [],
            extensions: new { originalKsefNumber = "1234563218-20270309-010000ABCDEF-12", originalSessionReferenceNumber = "20270309-SO-0000000000-0000000000-00" }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes("<Faktura>inna</Faktura>"u8.ToArray()));

        var result = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(KsefProblems.Status440, Assert.Single(result.Problems).Meaning);
    }

    [Fact]
    public async Task UploadKeptFromBefore_IsCheckedRatherThanSentAgain()
    {
        var submission = Submission();
        submission.Record.Ids.KsefSession = FakeKsef.SessionRef;
        submission.Record.Ids.KsefReference = FakeKsef.InvoiceRef;

        var result = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(_ksef.To("POST", "sessions/online/*/invoices"));
    }

    [Fact]
    public void Rewriting_ARejectedInvoice_ForgetsItsOldUpload()
    {
        var submission = Submission();
        submission.Record.Ids.KsefSession = FakeKsef.SessionRef;
        submission.Record.Ids.KsefReference = FakeKsef.InvoiceRef;

        new PolandModule().Write(_data, submission.Document, submission.Record);

        Assert.Null(submission.Record.Ids.KsefSession);
        Assert.Null(submission.Record.Ids.KsefReference);
    }

    [Fact]
    public async Task PollWithoutAnUpload_Sends()
    {
        var result = await Route().PollAsync(Submission(), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Single(_ksef.To("POST", "sessions/online/*/invoices"));
    }

    [Fact]
    public async Task PollThatCantReachKsef_TriesAgain()
    {
        var submission = Submission();
        submission.Record.Ids.KsefSession = FakeKsef.SessionRef;
        submission.Record.Ids.KsefReference = FakeKsef.InvoiceRef;
        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.Unreachable());

        var result = await Route().PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.True(result.TryAgain);
        Assert.Equal(KsefRoute.StillChecking, result.HistoryText);
    }

    [Fact]
    public async Task Unreachable_IssuesTheInvoiceOffline()
    {
        _ksef.On("POST", "auth/challenge", FakeKsef.Unreachable());
        var submission = Submission();

        var first = await Route().SendAsync(submission, CancellationToken.None);
        var second = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.WaitingToSend, first.Status);
        Assert.True(first.TryAgain);
        Assert.Equal(EInvoiceResults.IssuedOffline, first.HistoryText);
        Assert.Equal(EInvoiceResults.CouldNotReach, second.HistoryText);
        Assert.True(submission.Record.Offline);
        Assert.Equal(new DateTime(2027, 3, 11), submission.Record.Deadline!.Value.Date);
        Assert.Null(submission.Record.Ids.QrUrl2);
        Assert.StartsWith("https://qr-test.ksef.mf.gov.pl/invoice/" + PolandTestData.SellerNip + "/10-03-2027/", submission.Record.Ids.QrUrl);

        _ksef.On("POST", "auth/challenge", FakeKsef.Ok(new { challenge = "20270310-CR-1234567890-ABCDEF0123-45", timestampMs = 1804669200000L }));
        var sent = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, sent.Status);
        Assert.True(_ksef.To("POST", "sessions/online/*/invoices").Single().Json!["offlineMode"]!.GetValue<bool>());
    }

    [Fact]
    public async Task KsefDown_IssuesTheInvoiceOfflineWithQrCodeTwo()
    {
        using var offline = PolandTestData.Seal(PolandTestData.SellerNip);
        var credentials = _data.Settings.EInvoicing!.Credentials;
        credentials.KsefOfflineCertificate = PolandTestData.Pkcs12(offline, "offline");
        credentials.KsefOfflineCertificatePassword = "offline";
        _ksef.On("POST", "sessions/online/*/invoices", FakeKsef.Error(HttpStatusCode.ServiceUnavailable, 0, "Service Unavailable"));
        var submission = Submission();

        var result = await Route().SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceResults.IssuedOffline, result.HistoryText);
        Assert.True(submission.Record.Offline);
        Assert.StartsWith($"https://qr-test.ksef.mf.gov.pl/certificate/Nip/{PolandTestData.SellerNip}/{PolandTestData.SellerNip}/{offline.SerialNumber}/", submission.Record.Ids.QrUrl2);
    }

    [Fact]
    public async Task InvoiceDatedBeforeToday_IsSentInOfflineMode()
    {
        var result = await Route().SendAsync(Submission(Another("FV/2027/03/14", new DateTime(2027, 3, 9))), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.True(_ksef.To("POST", "sessions/online/*/invoices").Single().Json!["offlineMode"]!.GetValue<bool>());
    }

    [Fact]
    public async Task NoNip_AsksForItInSettings()
    {
        _data.Settings.Company.SalesTaxRegistrations.Clear();

        var connection = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.False(connection.Ok);
        Assert.Equal(KsefProblems.NoNip, connection.Summary);
        Assert.Empty(_ksef.Calls);
    }

    [Fact]
    public async Task NoCredentials_AsksForThemInSettings()
    {
        _data.Settings.EInvoicing!.Credentials.KsefToken = null;

        var connection = await Route().TestConnectionAsync(CancellationToken.None);
        var send = await Route().SendAsync(Submission(), CancellationToken.None);

        Assert.Equal(KsefProblems.NoCredentials, connection.Summary);
        Assert.Equal(KsefProblems.NoCredentials, send.HistoryText);
        Assert.True(send.TryAgain);
    }

    [Fact]
    public async Task TestConnection_WithAToken_ShowsWhenItExpires()
    {
        var result = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(KsefRoute.SignedInWithToken, result.Summary);
        Assert.Equal(EInvoiceEnvironment.Test, result.Environment);
        Assert.Equal(new DateTime(2028, 12, 31, 23, 59, 59, DateTimeKind.Utc), result.ValidUntil!.Value.AddTicks(-(result.ValidUntil.Value.Ticks % TimeSpan.TicksPerSecond)));
        Assert.Equal(result.ValidUntil, Settings.TokenValidUntil);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, Settings.LastConnectedAt);
    }

    [Fact]
    public async Task TestConnection_WithACertificate_SendsASignedRequest()
    {
        using var seal = PolandTestData.Seal(PolandTestData.SellerNip);
        var credentials = _data.Settings.EInvoicing!.Credentials;
        credentials.KsefToken = null;
        credentials.KsefCertificate = PolandTestData.Pkcs12(seal, "pieczęć");
        credentials.KsefCertificatePassword = "pieczęć";
        Settings.SignIn = KsefSignIn.Certificate;

        var result = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(KsefRoute.SignedInWithCertificate, result.Summary);
        Assert.Equal(seal.NotAfter.ToUniversalTime(), result.ValidUntil);
        Assert.Empty(_ksef.To("POST", "auth/ksef-token"));
        var request = _ksef.To("POST", "auth/xades-signature").Single();
        Assert.Equal("application/xml", request.ContentType);

        var xml = new XmlDocument { PreserveWhitespace = true };
        xml.LoadXml(request.Text);
        Assert.Equal("AuthTokenRequest", xml.DocumentElement!.LocalName);
        Assert.Equal("http://ksef.mf.gov.pl/auth/token/2.0", xml.DocumentElement.NamespaceURI);
        Assert.Contains("20270310-CR-1234567890-ABCDEF0123-45", request.Text);
        Assert.Contains(PolandTestData.SellerNip, request.Text);
        Assert.Contains("SignedProperties", request.Text);
        var signature = new SignedXml(xml);
        signature.LoadXml((XmlElement)xml.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
        var signer = signature.KeyInfo.OfType<KeyInfoX509Data>().Single().Certificates!.Cast<X509Certificate2>().Single();
        Assert.Equal(seal.Thumbprint, signer.Thumbprint);
        Assert.True(signature.CheckSignature(seal, verifySignatureOnly: true));
    }

    [Fact]
    public async Task TestConnection_WithTheWrongCertificatePassword_SaysSo()
    {
        using var seal = PolandTestData.Seal(PolandTestData.SellerNip);
        var credentials = _data.Settings.EInvoicing!.Credentials;
        credentials.KsefCertificate = PolandTestData.Pkcs12(seal, "pieczęć");
        credentials.KsefCertificatePassword = "inne";
        Settings.SignIn = KsefSignIn.Certificate;

        var result = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(KsefProblems.CertificateUnreadable, result.Summary);
    }

    [Fact]
    public async Task TestConnection_WhenKsefIsDown_SaysItCantBeReached()
    {
        _ksef.On("POST", "auth/challenge", FakeKsef.Unreachable());

        var result = await Route().TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(KsefProblems.Unreachable, result.Summary);
    }

    [Fact]
    public async Task Upo_IsDownloadedOnceAndKeptAsAReceipt()
    {
        var submission = Submission();
        submission.Record.Ids.KsefNumber = FakeKsef.KsefNumber;
        submission.Record.Ids.KsefSession = FakeKsef.SessionRef;

        var result = await Route().FollowUpAsync(submission, KsefRoute.UpoFollowUp, CancellationToken.None);
        await Route().FollowUpAsync(submission, KsefRoute.UpoFollowUp, CancellationToken.None);

        Assert.Equal(KsefRoute.UpoDownloaded, result.HistoryText);
        var upo = Assert.Single(submission.Record.Receipts);
        Assert.Equal("UPO", upo.Kind);
        Assert.Equal("UPO-" + FakeKsef.KsefNumber + ".xml", upo.FileName);
        Assert.Contains(FakeKsef.KsefNumber, Encoding.UTF8.GetString(upo.Content));
        Assert.Single(_ksef.To("GET", "sessions/*/invoices/ksef/*/upo"));
    }

    [Fact]
    public async Task UpoNotReady_TriesAgain()
    {
        var submission = Submission();
        submission.Record.Ids.KsefNumber = FakeKsef.KsefNumber;
        submission.Record.Ids.KsefSession = FakeKsef.SessionRef;
        _ksef.On("GET", "sessions/*/invoices/ksef/*/upo", FakeKsef.Error(HttpStatusCode.NotFound, 0, "UPO nie jest jeszcze dostępne"));

        var result = await Route().FollowUpAsync(submission, KsefRoute.UpoFollowUp, CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(KsefRoute.UpoNotReady, result.HistoryText);
        Assert.Empty(submission.Record.Receipts);
    }

    private static object Metadata(string ksefNumber, string number, string stored) => new
    {
        ksefNumber,
        invoiceNumber = number,
        issueDate = "2027-03-05",
        invoicingDate = stored,
        acquisitionDate = stored,
        permanentStorageDate = stored,
        seller = new { nip = "5265877635", name = "Dostawca S.A." },
        buyer = new { identifier = new { type = "Nip", value = PolandTestData.SellerNip }, name = "Wisła Usługi Sp. z o.o." },
        netAmount = 100m,
        grossAmount = 123m,
        vatAmount = 23m,
        currency = "PLN",
        invoicingMode = "Online",
        invoiceType = "Vat",
        formCode = new { systemCode = "FA (3)", schemaVersion = "1-0E", value = "FA" },
        isSelfInvoicing = false,
        hasAttachment = false,
        invoiceHash = "hash"
    };

    private byte[] SupplierFile(string number)
    {
        var (data, invoice) = PolandTestData.Company();
        invoice.InvoiceNumber = number;
        return PolandTestData.Write(data, PolandTestData.Document(data, invoice));
    }

    [Fact]
    public async Task Incoming_FetchesEveryPageAndCarriesOnFromKsefsMark()
    {
        _ksef.On("POST", "invoices/query/metadata",
            FakeKsef.Ok(new { hasMore = true, isTruncated = false, invoices = new[] { Metadata("5265877635-20270305-010000000001-01", "D/1", "2027-03-05T10:00:00Z"), Metadata("5265877635-20270305-010000000002-02", "D/2", "2027-03-05T11:00:00Z") } }),
            FakeKsef.Ok(new { hasMore = false, isTruncated = false, permanentStorageHwmDate = "2027-03-10T08:55:00Z", invoices = new[] { Metadata("5265877635-20270306-010000000003-03", "D/3", "2027-03-06T10:00:00Z") } }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes(SupplierFile("D/1")));

        var found = await Route().FetchIncomingAsync(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        Assert.Equal(3, found.Count);
        var first = found[0];
        Assert.Equal(EInvoiceCountry.Poland, first.Country);
        Assert.Equal(IncomingEInvoiceSource.TaxSystem, first.Source);
        Assert.Equal("5265877635-20270305-010000000001-01", first.SystemId);
        Assert.Equal("PL5265877635", first.SupplierTaxId);
        Assert.Equal("Dostawca S.A.", first.SupplierName);
        Assert.Equal("D/1", first.Number);
        Assert.Equal(123m, first.Total);
        Assert.Equal("PLN", first.Currency);
        Assert.Equal(EInvoiceSourceFormat.KsefFa3, first.Format);
        Assert.Equal(IncomingEInvoiceStatus.New, first.Status);
        Assert.Equal(new DateTime(2027, 3, 24), first.DueDate);
        Assert.Equal("5265877635-20270305-010000000001-01.xml", first.FileName);
        Assert.NotEmpty(first.File);
        Assert.Equal(new DateTime(2027, 3, 10, 8, 55, 0, DateTimeKind.Utc), Settings.IncomingFrom);

        var queries = _ksef.To("POST", "invoices/query/metadata").ToList();
        Assert.Contains("pageOffset=0", queries[0].Query);
        Assert.Contains("pageOffset=100", queries[1].Query);
        Assert.Contains("sortOrder=Asc", queries[0].Query);
        Assert.Equal("Subject2", queries[0].Json!["subjectType"]!.GetValue<string>());
        Assert.Equal("PermanentStorage", queries[0].Json!["dateRange"]!["dateType"]!.GetValue<string>());
        Assert.Equal("2027-03-01T00:00:00.000Z", queries[0].Json!["dateRange"]!["from"]!.GetValue<string>());

        await Route().FetchIncomingAsync(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);
        Assert.Equal("2027-03-10T08:55:00.000Z", _ksef.To("POST", "invoices/query/metadata").Last().Json!["dateRange"]!["from"]!.GetValue<string>());
    }

    [Fact]
    public async Task Incoming_AfterALongGap_CatchesUpNinetyDaysAtATime()
    {
        await Route().FetchIncomingAsync(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        Assert.Equal(new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc), Settings.IncomingFrom);
        Assert.Equal("2026-12-30T00:00:00.000Z", _ksef.To("POST", "invoices/query/metadata").Single().Json!["dateRange"]!["to"]!.GetValue<string>());
    }

    [Fact]
    public async Task Incoming_NotReadyToDownload_StopsAndCarriesOnFromThatInvoice()
    {
        _ksef.On("POST", "invoices/query/metadata", FakeKsef.Ok(new
        {
            hasMore = false, isTruncated = false, permanentStorageHwmDate = "2027-03-10T08:55:00Z",
            invoices = new[] { Metadata("5265877635-20270305-010000000001-01", "D/1", "2027-03-05T10:00:00Z"), Metadata("5265877635-20270305-010000000002-02", "D/2", "2027-03-05T11:00:00Z") }
        }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes(SupplierFile("D/1")), FakeKsef.Error(HttpStatusCode.BadRequest, 21165, "Faktura nie jest jeszcze dostępna"));

        var found = await Route().FetchIncomingAsync(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        Assert.Single(found);
        Assert.Equal(new DateTime(2027, 3, 5, 11, 0, 0, DateTimeKind.Utc), Settings.IncomingFrom);
    }

    [Fact]
    public async Task Incoming_TakesAtMostOneBatchPerFetch()
    {
        var invoices = Enumerable.Range(1, KsefRoute.IncomingPerFetch + 5)
            .Select(i => Metadata($"5265877635-20270305-0100000000{i:00}-01", "D/" + i, new DateTime(2027, 3, 5, 0, 0, 0, DateTimeKind.Utc).AddMinutes(i).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")))
            .ToArray();
        _ksef.On("POST", "invoices/query/metadata", FakeKsef.Ok(new { hasMore = false, isTruncated = false, permanentStorageHwmDate = "2027-03-10T08:55:00Z", invoices }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes(SupplierFile("D/1")));

        var found = await Route().FetchIncomingAsync(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        Assert.Equal(KsefRoute.IncomingPerFetch, found.Count);
        Assert.Equal(new DateTime(2027, 3, 5, 0, KsefRoute.IncomingPerFetch + 1, 0, DateTimeKind.Utc), Settings.IncomingFrom);
    }

    [Fact]
    public async Task Incoming_InALayoutArgoCantRead_NeedsALook()
    {
        _ksef.On("POST", "invoices/query/metadata", FakeKsef.Ok(new
        {
            hasMore = false, isTruncated = false, invoices = new[] { Metadata("5265877635-20270305-010000000001-01", "D/1", "2027-03-05T10:00:00Z") }
        }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes("<Faktura xmlns=\"http://crd.gov.pl/wzor/2023/06/29/12648/\"/>"u8.ToArray()));

        var found = await Route().FetchIncomingAsync(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        var invoice = Assert.Single(found);
        Assert.Equal(IncomingEInvoiceStatus.NeedsALook, invoice.Status);
        Assert.Equal(KsefRoute.UnreadableIncoming, invoice.Note);
        Assert.Equal("D/1", invoice.Number);
    }

    [Fact]
    public async Task Incoming_PastKsefsMark_FindsNothingYet()
    {
        _ksef.On("POST", "invoices/query/metadata", FakeKsef.Error(HttpStatusCode.BadRequest, 21183, "Zakres dat poza HWM"));

        var found = await Route().FetchIncomingAsync(new DateTime(2027, 3, 1, 0, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        Assert.Empty(found);
    }
}
