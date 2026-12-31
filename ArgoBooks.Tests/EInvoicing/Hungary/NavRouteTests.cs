using System.IO.Compression;
using System.Net;
using System.Text;
using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class NavRouteTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeNav _nav = new();

    public NavRouteTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    private ManualClock Clock => _scope.Clock;

    private NavRoute Route(CompanyData data) => new(EInvoiceRouteContext.For(data, EInvoiceCountry.Hungary, _nav.Client(), Clock));

    private static (CompanyData Data, Invoice Invoice, EInvoiceSubmission Submission) Ready(CompanyData? company = null)
    {
        var data = company ?? Company();
        var invoice = Invoice(data);
        invoice.Status = InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Hungary, invoice, null);
        var file = NavInvoiceDataWriter.Write(data, document);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Hungary, Format = EInvoiceFormat.NavInvoiceData, Route = EInvoiceRouteKind.Direct,
            Environment = EInvoiceEnvironment.Test, Status = EInvoiceStatus.Sending, File = file, FileName = "NAV_DUNA.xml"
        };
        invoice.EInvoice = record;
        return (data, invoice, Submission(invoice.Id, record, document, file));
    }

    private static EInvoiceSubmission Submission(string id, EInvoiceRecord record, EInvoiceDocument document, byte[] file) => new()
    {
        Kind = EInvoiceDocumentKind.Invoice, DocumentId = id, Record = record, Document = document,
        File = new EInvoiceFile { Content = file, FileName = record.FileName ?? string.Empty, Format = EInvoiceFormat.NavInvoiceData }
    };

    [Fact]
    public async Task TestConnection_ExchangesAToken()
    {
        _nav.Answer("tokenExchange", TokenResponse());

        var result = await Route(Company()).TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(NavRoute.Connected, result.Summary);
        Assert.Equal(EInvoiceEnvironment.Test, result.Environment);
        Assert.Equal(new DateTime(2027, 3, 10, 9, 5, 0, DateTimeKind.Utc), result.ValidUntil);
        Assert.Equal(NavClient.TestUrl + "/tokenExchange", _nav.Requests.Single().Message.RequestUri!.ToString());
    }

    [Fact]
    public async Task Production_UsesTheProductionAddress()
    {
        var data = Company();
        data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Hungary).Environment = EInvoiceEnvironment.Production;
        _nav.Answer("tokenExchange", TokenResponse());

        await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.Equal(NavClient.ProductionUrl + "/tokenExchange", _nav.Requests.Single().Message.RequestUri!.ToString());
    }

    [Fact]
    public async Task TestConnection_SaysWhatIsWrongWithTheLogin()
    {
        _nav.Answer("tokenExchange", ErrorResponse("INVALID_SECURITY_USER", "Helytelen authentikációs adatok!"), HttpStatusCode.BadRequest);

        var result = await Route(Company()).TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(NavMessages.LoginMeaning, result.Summary);
    }

    [Fact]
    public async Task TestConnection_WithAWrongExchangeKey_SaysSo()
    {
        _nav.Answer("tokenExchange", TokenResponse("zzzzzzzzzzzzzzzz"));

        var result = await Route(Company()).TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(NavMessages.ExchangeKeyMeaning, result.Summary);
    }

    [Fact]
    public async Task TestConnection_WithoutTheTechnicalUser_AsksForIt()
    {
        var result = await Route(Company(credentials: false)).TestConnectionAsync(CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal(NavRoute.MissingDetails, result.Summary);
        Assert.Empty(_nav.Requests);
    }

    [Fact]
    public async Task Send_ReportsTheInvoiceWithASignedRequest()
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ManageResponse("TX0001"));

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Equal("TX0001", result.Ids!.NavTransactionId);
        Assert.Equal(NavRoute.PollEvery, result.CheckAgainAfter);
        Assert.Null(submission.Record.Ids.NavSubmittedAt);

        var request = _nav.Requests.Single(r => r.Operation == "manageInvoice");
        AssertValid(request.Raw);
        var body = request.Body.Root!;
        var api = NavXml.ApiNs;
        var common = NavXml.CommonNs;
        Assert.Equal(Token, body.Element(api + "exchangeToken")!.Value);
        var operation = body.Descendants(api + "invoiceOperation").Single(e => e.Element(api + "index") != null);
        Assert.Equal("CREATE", operation.Element(api + "invoiceOperation")!.Value);
        Assert.Equal(submission.File.Content, Convert.FromBase64String(operation.Element(api + "invoiceData")!.Value));

        var user = body.Element(common + "user")!;
        Assert.Equal(NavCrypto.PasswordHash(Password), user.Element(common + "passwordHash")!.Value);
        Assert.Equal("12345678", user.Element(common + "taxNumber")!.Value);
        var header = body.Element(common + "header")!;
        var requestId = header.Element(common + "requestId")!.Value;
        Assert.Matches("^[+a-zA-Z0-9_]{1,30}$", requestId);
        Assert.Equal(requestId, result.Ids.NavRequestId);
        var timestamp = DateTime.Parse(header.Element(common + "timestamp")!.Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        Assert.Equal(NavCrypto.RequestSignature(requestId, timestamp, SigningKey, [("CREATE", operation.Element(api + "invoiceData")!.Value)]),
            user.Element(common + "requestSignature")!.Value);
        Assert.Equal(NavSoftware.SoftwareId, body.Element(api + "software")!.Element(api + "softwareId")!.Value);
        Assert.DoesNotContain(Password, Encoding.UTF8.GetString(request.Raw));
        Assert.DoesNotContain(SigningKey, Encoding.UTF8.GetString(request.Raw));
        Assert.DoesNotContain(ExchangeKey, Encoding.UTF8.GetString(request.Raw));
    }

    [Fact]
    public async Task EveryRequest_IsValidAgainstInvoiceApi()
    {
        var client = new NavClient(_nav.Client(), Credentials, EInvoiceEnvironment.Test, Clock);
        _nav.Answer("tokenExchange", TokenResponse())
            .Answer("queryTransactionStatus", StatusResponse("DONE"))
            .Answer("queryTransactionList", Response("QueryTransactionListResponse", "<transactionListResult><currentPage>1</currentPage><availablePage>1</availablePage></transactionListResult>"))
            .Answer("queryInvoiceDigest", Response("QueryInvoiceDigestResponse", "<invoiceDigestResult><currentPage>1</currentPage><availablePage>1</availablePage></invoiceDigestResult>"))
            .Answer("queryInvoiceData", Response("QueryInvoiceDataResponse"))
            .Answer("queryTaxpayer", Response("QueryTaxpayerResponse", "<taxpayerValidity>false</taxpayerValidity>"))
            .Answer("manageAnnulment", Response("ManageAnnulmentResponse", "<transactionId>TXA</transactionId>"));

        await client.TokenExchangeAsync(CancellationToken.None);
        await client.QueryTransactionStatusAsync("TX0001", true, CancellationToken.None);
        await client.QueryTransactionListAsync(Clock.GetUtcNow().UtcDateTime.AddHours(-1), Clock.GetUtcNow().UtcDateTime, 1, CancellationToken.None);
        await client.QueryInvoiceDigestAsync("INBOUND", Clock.GetUtcNow().UtcDateTime.AddDays(-1), Clock.GetUtcNow().UtcDateTime, 1, CancellationToken.None);
        Assert.Null(await client.QueryInvoiceDataAsync("A-1", "INBOUND", "11111111", null, CancellationToken.None));
        Assert.False((await client.QueryTaxpayerAsync("87654321", CancellationToken.None))!.Valid);
        await client.ManageAnnulmentAsync(Token, [Encoding.UTF8.GetBytes("<x/>")], CancellationToken.None);

        Assert.Equal(7, _nav.Requests.Count);
        foreach (var request in _nav.Requests)
            AssertValid(request.Raw);
    }

    [Fact]
    public void TheDocumentedAnswers_AreValidAgainstInvoiceApi()
    {
        AssertValid(Encoding.UTF8.GetBytes(TokenResponse()));
        AssertValid(Encoding.UTF8.GetBytes(ManageResponse()));
        AssertValid(Encoding.UTF8.GetBytes(StatusResponse("DONE", Business("WARN", "INCORRECT_HEAD_DATA_CURRENCY_CODE_HUF", "Árfolyam", 1))));
        AssertValid(Encoding.UTF8.GetBytes(StatusResponse("ABORTED", Technical("ERROR", "SCHEMA_VIOLATION", "Hiba"))));
        AssertValid(Encoding.UTF8.GetBytes(ErrorResponse("INVALID_REQUEST", "Hiba", Technical("ERROR", "SCHEMA_VIOLATION", "Hiba"))));
        AssertValid(Encoding.UTF8.GetBytes(ExceptionResponse("INVALID_REQUEST", "Hiba")));
        AssertValid(Encoding.UTF8.GetBytes(TaxpayerResponse()));
        AssertValid(Encoding.UTF8.GetBytes(DigestResponse()));
        AssertValid(Encoding.UTF8.GetBytes(DataResponse(File.ReadAllBytes(Fixture("Data", "Belfoldi termekertekesites.xml")), compressed: true)));
    }

    [Theory]
    [InlineData("RECEIVED")]
    [InlineData("PROCESSING")]
    [InlineData("SAVED")]
    public async Task Poll_WhileNavIsStillWorking_AsksAgainLater(string status)
    {
        var (data, _, submission) = Ready();
        submission.Record.Ids.NavTransactionId = "TX0001";
        _nav.Answer("queryTransactionStatus", StatusResponse(status));

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.False(result.TryAgain);
        Assert.Equal(NavRoute.PollEvery, result.CheckAgainAfter);
    }

    [Fact]
    public async Task Poll_Done_IsAcceptedAndKeepsTheWarnings()
    {
        var (data, _, submission) = Ready();
        submission.Record.Ids.NavTransactionId = "TX0001";
        _nav.Answer("queryTransactionStatus", StatusResponse("DONE",
            Business("WARN", "UNINTENDED_MODIFICATION_DELIVERY_DATE", "A teljesítés dátuma eltér", 1) +
            Business("WARN", "INCORRECT_SUMMARY_DATA_BY_VATRATE", "Az összesítő eltér")));

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal(NavRoute.AcceptedWithWarnings, result.HistoryText);
        Assert.Equal(new[] { "NAV UNINTENDED_MODIFICATION_DELIVERY_DATE", "NAV INCORRECT_SUMMARY_DATA_BY_VATRATE" }, result.Problems.Select(p => p.Code));
        Assert.Equal(NavMessages.SupplyDateMeaning, result.Problems[0].Meaning);
        Assert.Equal(NavMessages.WarningMeaning, result.Problems[1].Meaning);
        Assert.Equal("A teljesítés dátuma eltér", result.Problems[0].SystemText);
        var receipt = Assert.Single(result.Receipts);
        Assert.Equal("DONE", receipt.Summary);

        EInvoiceResults.Apply(submission.Record, result, Clock.GetUtcNow().UtcDateTime, IssueDay);
        Assert.Equal(2, submission.Record.Problems.Count);
    }

    [Fact]
    public async Task Poll_Done_WithoutWarnings_IsPlainlyAccepted()
    {
        var (data, _, submission) = Ready();
        submission.Record.Ids.NavTransactionId = "TX0001";
        _nav.Answer("queryTransactionStatus", StatusResponse("DONE"));

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(result.Problems);
        Assert.Null(result.HistoryText);
    }

    [Fact]
    public async Task Poll_Aborted_IsRejectedWithEveryReason()
    {
        var (data, _, submission) = Ready();
        submission.Record.Ids.NavTransactionId = "TX0001";
        _nav.Answer("queryTransactionStatus", StatusResponse("ABORTED",
            Technical("ERROR", "SCHEMA_VIOLATION", "cvc-pattern-valid") +
            Business("ERROR", "INVOICE_NUMBER_NOT_UNIQUE", "A számlaszám már létezik") +
            Business("ERROR", "INCORRECT_LINE_CALCULATION_NET_AMOUNT", "Hibás nettó", 2)));

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(new[] { "NAV SCHEMA_VIOLATION", "NAV INVOICE_NUMBER_NOT_UNIQUE", "NAV INCORRECT_LINE_CALCULATION_NET_AMOUNT" }, result.Problems.Select(p => p.Code));
        Assert.Equal(NavMessages.NumberUsedMeaning, result.Problems[1].Meaning);
        Assert.Equal((EInvoiceFieldTarget.Line, 1), (result.Problems[2].Field!.Target, result.Problems[2].Field!.LineIndex));

        EInvoiceResults.Apply(submission.Record, result, Clock.GetUtcNow().UtcDateTime, IssueDay);
        Assert.Equal(EInvoiceDeadlines.ToResend(EInvoiceCountry.Hungary, Clock.GetUtcNow().UtcDateTime, IssueDay), submission.Record.Deadline);
    }

    public static TheoryData<HttpStatusCode, string, bool> Errors() => new()
    {
        { HttpStatusCode.BadRequest, "INVALID_SECURITY_USER", true },
        { HttpStatusCode.BadRequest, "NOT_REGISTERED_CUSTOMER", true },
        { HttpStatusCode.Unauthorized, "INVALID_CUSTOMER", true },
        { HttpStatusCode.Unauthorized, "INVALID_USER_RELATION", true },
        { HttpStatusCode.Forbidden, "FORBIDDEN", true },
        { HttpStatusCode.BadRequest, "INVALID_REQUEST_SIGNATURE", true },
        { HttpStatusCode.BadRequest, "INVALID_TIMESTAMP", true },
        { HttpStatusCode.BadRequest, "INVALID_EXCHANGE_TOKEN", false },
        { HttpStatusCode.BadRequest, "REQUEST_ID_NOT_UNIQUE", false },
        { HttpStatusCode.ServiceUnavailable, "MAINTENANCE_MODE", false },
        { (HttpStatusCode)527, "MAINTENANCE_MODE", false },
        { HttpStatusCode.InternalServerError, "OPERATION_FAILED", false },
        { HttpStatusCode.TooManyRequests, "TOO_MANY_REQUESTS", false }
    };

    /// <summary>Faults only the business can fix wait with a problem pointing at Settings; outages, throttling and expired tokens just wait.</summary>
    [Theory]
    [MemberData(nameof(Errors))]
    public async Task Send_ErrorsThatPass_WaitAndTryAgain(HttpStatusCode status, string code, bool login)
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ErrorResponse(code, "Hiba"), status, TimeSpan.FromSeconds(1));

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(EInvoiceStatus.WaitingToSend, result.Status);
        Assert.Null(submission.Record.Ids.NavSubmittedAt);
        if (login)
        {
            Assert.Equal(NavRoute.LoginRefused, result.HistoryText);
            Assert.Equal("NAV " + code, Assert.Single(submission.Record.Problems).Code);
        }
        else
        {
            Assert.Contains(result.HistoryText, new[] { NavRoute.NavDown, NavRoute.CouldNotReachNav });
            Assert.Empty(submission.Record.Problems);
        }
    }

    [Fact]
    public async Task Send_AnUnreadableRequest_IsRejectedWithNavsReasons()
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse())
            .Answer("manageInvoice", ErrorResponse("INVALID_REQUEST", "Érvénytelen kérés", Technical("ERROR", "SCHEMA_VIOLATION", "cvc-complex-type")), HttpStatusCode.BadRequest);

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("NAV SCHEMA_VIOLATION", "cvc-complex-type"), (problem.Code, problem.SystemText));
    }

    [Fact]
    public async Task Send_AGeneralException_IsRejected()
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ExceptionResponse("INVALID_REQUEST", "Nem jól formázott XML"), HttpStatusCode.BadRequest);

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(NavMessages.SoftwareMeaning, Assert.Single(result.Problems).Meaning);
    }

    [Fact]
    public async Task Send_AWrongAddress_WaitsRatherThanRejecting()
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse());

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.True(result.TryAgain);
    }

    [Fact]
    public async Task Send_WithoutTheTechnicalUser_WaitsForIt()
    {
        var (data, _, submission) = Ready(Company(credentials: false));

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(NavRoute.MissingDetails, result.HistoryText);
        Assert.Empty(_nav.Requests);
    }

    [Fact]
    public async Task Send_ATimeout_RemembersTheSubmissionThenFindsItInTheTransactionList()
    {
        var (data, _, submission) = Ready();
        _nav.Answer("tokenExchange", TokenResponse()).Fail("manageInvoice", new TaskCanceledException("timed out"));
        var route = Route(data);

        var first = await route.SendAsync(submission, CancellationToken.None);

        Assert.True(first.TryAgain);
        Assert.Equal(Clock.GetUtcNow().UtcDateTime, submission.Record.Ids.NavSubmittedAt);
        Assert.NotNull(submission.Record.Ids.NavRequestId);

        Clock.Advance(TimeSpan.FromMinutes(1));
        var tooSoon = await route.SendAsync(submission, CancellationToken.None);
        Assert.Equal(NavRoute.CheckingLost, tooSoon.HistoryText);

        Clock.Advance(TimeSpan.FromMinutes(5));
        var original = Convert.ToBase64String(submission.File.Content);
        var other = Convert.ToBase64String(File.ReadAllBytes(Fixture("Data", "Belfoldi termekertekesites.xml")));
        _nav.Answer("queryTransactionList", Response("QueryTransactionListResponse",
                "<transactionListResult><currentPage>1</currentPage><availablePage>1</availablePage>" + Transaction("TXOTHER") + Transaction("TXLOST") + "</transactionListResult>"))
            .Answer("queryTransactionStatus", StatusResponse("DONE", originalRequest: other))
            .Answer("queryTransactionStatus", StatusResponse("PROCESSING", originalRequest: original));

        var found = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, found.Status);
        Assert.Equal("TXLOST", found.Ids!.NavTransactionId);
        Assert.Null(submission.Record.Ids.NavSubmittedAt);
        Assert.Single(_nav.Requests, r => r.Operation == "manageInvoice");
        Assert.All(_nav.Bodies("queryTransactionStatus"), b => Assert.Equal("true", b.Root!.Element(NavXml.ApiNs + "returnOriginalRequest")!.Value));
    }

    [Fact]
    public async Task Send_ALostSubmissionNavNeverGot_IsSentAgain()
    {
        var (data, _, submission) = Ready();
        submission.Record.Ids.NavSubmittedAt = Clock.GetUtcNow().UtcDateTime.AddMinutes(-10);
        _nav.Answer("queryTransactionList", Response("QueryTransactionListResponse",
                "<transactionListResult><currentPage>1</currentPage><availablePage>1</availablePage></transactionListResult>"))
            .Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ManageResponse("TXNEW"));

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal("TXNEW", result.Ids!.NavTransactionId);
    }

    [Fact]
    public async Task Send_AChange_WaitsUntilNavHasAcceptedTheOriginal()
    {
        var (data, invoice, _) = Ready();
        invoice.EInvoice!.Status = EInvoiceStatus.Sending;
        var document = EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Hungary, invoice, null);
        document.PrecedingInvoices.Add(new EInvoicePrecedingInvoice { Number = invoice.InvoiceNumber });
        (document.Country.Hungary ??= new EInvoiceHungaryData()).Operation = "MODIFY";
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Hungary, Status = EInvoiceStatus.Sending, File = [1] };

        var result = await Route(data).SendAsync(Submission("NOTE-1", record, document, [1]), CancellationToken.None);

        Assert.True(result.TryAgain);
        Assert.Equal(NavRoute.WaitingForOriginal, result.HistoryText);
        Assert.Empty(_nav.Requests);
    }

    [Fact]
    public async Task Fetch_ReadsSupplierInvoicesWithTheirData()
    {
        var data = Company();
        var plain = File.ReadAllBytes(Fixture("Data", "Belfoldi termekertekesites.xml"));
        var foreign = File.ReadAllBytes(Fixture("Data", "Belfoldi devizas szamla.xml"));
        _nav.Answer("queryInvoiceDigest", DigestResponse())
            .Answer("queryInvoiceData", DataResponse(plain, compressed: false))
            .Answer("queryInvoiceData", DataResponse(foreign, compressed: true));

        var fetched = await Route(data).FetchIncomingAsync(Clock.GetUtcNow().UtcDateTime.AddDays(-1), CancellationToken.None);

        Assert.Equal(2, fetched.Count);
        Assert.All(fetched, f => Assert.Equal((EInvoiceCountry.Hungary, IncomingEInvoiceSource.TaxSystem, EInvoiceSourceFormat.NavInvoiceData, IncomingEInvoiceStatus.New),
            (f.Country!.Value, f.Source, f.Format, f.Status)));
        Assert.Equal(("SUP-1", "22222222", "Beszállító Kft."), (fetched[0].Number, fetched[0].SupplierTaxId, fetched[0].SupplierName));
        Assert.Equal(plain, fetched[0].File);
        Assert.Equal(foreign, fetched[1].File);
        Assert.Equal("22222222/SUP-1", fetched[0].SystemId);
        Assert.Equal(new NavInvoiceDataReader().Read(plain).Totals.TaxInclusive, fetched[0].Total);
        var query = _nav.Bodies("queryInvoiceData").First().Root!.Descendants(NavXml.ApiNs + "invoiceNumberQuery").Single();
        Assert.Equal(("SUP-1", "INBOUND", "22222222"), (query.Element(NavXml.ApiNs + "invoiceNumber")!.Value,
            query.Element(NavXml.ApiNs + "invoiceDirection")!.Value, query.Element(NavXml.ApiNs + "supplierTaxNumber")!.Value));
    }

    [Fact]
    public async Task Fetch_SplitsLongPeriodsIntoNavs35DayWindows()
    {
        var data = Company();
        for (var i = 0; i < 3; i++)
            _nav.Answer("queryInvoiceDigest", Response("QueryInvoiceDigestResponse", "<invoiceDigestResult><currentPage>1</currentPage><availablePage>1</availablePage></invoiceDigestResult>"));

        await Route(data).FetchIncomingAsync(Clock.GetUtcNow().UtcDateTime.AddDays(-80), CancellationToken.None);

        var windows = _nav.Bodies("queryInvoiceDigest").Select(b => b.Root!.Descendants(NavXml.ApiNs + "insDate").Single()).ToList();
        Assert.Equal(3, windows.Count);
        Assert.All(windows, w => Assert.True(
            DateTimeOffset.Parse(w.Element(NavXml.ApiNs + "dateTimeTo")!.Value) - DateTimeOffset.Parse(w.Element(NavXml.ApiNs + "dateTimeFrom")!.Value) <= TimeSpan.FromDays(35)));
    }

    [Fact]
    public async Task LookUp_FillsACustomerFromQueryTaxpayer()
    {
        _nav.Answer("queryTaxpayer", TaxpayerResponse());

        var taxpayer = await Route(Company()).LookUpTaxpayerAsync("87654321-2-13", CancellationToken.None);

        Assert.True(taxpayer!.Valid);
        Assert.Equal("Tisza Szolgáltató Zrt.", taxpayer.Name);
        Assert.Equal("87654321-2-13", taxpayer.TaxNumber!.ToString());
        Assert.Equal(("6720", "Szeged", "Petőfi Sándor utca 12"), (taxpayer.Address!.PostCode, taxpayer.Address.City, taxpayer.Address.Line1));
        Assert.Equal("87654321", _nav.Bodies("queryTaxpayer").Single().Root!.Element(NavXml.ApiNs + "taxNumber")!.Value);
    }

    [Fact]
    public async Task Annulment_IsAskedForThenAppliedOnceApproved()
    {
        var (data, invoice, _) = Ready();
        var record = invoice.EInvoice!;
        record.Status = EInvoiceStatus.Accepted;
        _nav.Answer("tokenExchange", TokenResponse())
            .Answer("manageAnnulment", Response("ManageAnnulmentResponse", "<transactionId>TXANNUL</transactionId>"))
            .Answer("queryTransactionStatus", StatusResponse("DONE", annulment: "VERIFICATION_PENDING"))
            .Answer("queryTransactionStatus", StatusResponse("DONE", annulment: "VERIFICATION_DONE"));
        var route = Route(data);

        var asked = await route.RequestAnnulmentAsync(record, invoice.InvoiceNumber, "ERRATIC_DATA", "Hibás adattartalom", CancellationToken.None);

        Assert.True(asked.Ok);
        Assert.Equal("TXANNUL", record.Ids.NavAnnulmentTransactionId);
        var sent = _nav.Bodies("manageAnnulment").Single().Root!.Descendants(NavXml.ApiNs + "invoiceAnnulment").Single().Value;
        var annulment = Convert.FromBase64String(sent);
        AssertValid(annulment);
        Assert.Equal("ERRATIC_DATA", XDocument.Load(new MemoryStream(annulment)).Root!.Element(NavXml.AnnulNs + "annulmentCode")!.Value);

        var pending = await route.CheckAnnulmentAsync(record, IssueDay, CancellationToken.None);
        Assert.Equal(("VERIFICATION_PENDING", EInvoiceStatus.Accepted), (pending.Status, record.Status));

        var done = await route.CheckAnnulmentAsync(record, IssueDay, CancellationToken.None);
        Assert.Equal(("VERIFICATION_DONE", EInvoiceStatus.Rejected), (done.Status, record.Status));
        Assert.Equal(NavRoute.AnnulledMeaning, Assert.Single(record.Problems).Meaning);
        Assert.NotNull(record.Deadline);
    }

    [Fact]
    public async Task Annulment_OnlyForAnAcceptedReport()
    {
        var (data, invoice, _) = Ready();

        var result = await Route(data).RequestAnnulmentAsync(invoice.EInvoice!, invoice.InvoiceNumber, "ERRATIC_DATA", "x", CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Empty(_nav.Requests);
    }

    [Fact]
    public async Task TheOutbox_SendsAnIssuedInvoiceAndRecordsNavsAnswer()
    {
        var data = Company();
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ManageResponse("TX0042"))
            .Answer("queryTransactionStatus", StatusResponse("DONE"));
        var outbox = new EInvoiceOutboxService(Clock, _nav.Client());

        await outbox.RunAsync(data);
        Assert.Equal((EInvoiceStatus.Sending, "TX0042"), (invoice.EInvoice!.Status, invoice.EInvoice.Ids.NavTransactionId));

        Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
        Assert.Single(invoice.EInvoice.Receipts);
        Assert.Null(invoice.EInvoice.Deadline);
    }

    private static string Transaction(string id) =>
        $"<transaction><insDate>2027-03-10T09:00:00.000Z</insDate><insCusUser>{Login}</insCusUser><source>MGM</source><transactionId>{id}</transactionId>" +
        "<requestStatus>FINISHED</requestStatus><technicalAnnulment>false</technicalAnnulment><originalRequestVersion>3.0</originalRequestVersion><itemCount>1</itemCount></transaction>";

    private static string DigestResponse() => Response("QueryInvoiceDigestResponse",
        "<invoiceDigestResult><currentPage>1</currentPage><availablePage>1</availablePage>" +
        Digest("SUP-1") + Digest("SUP-2") + "</invoiceDigestResult>");

    private static string Digest(string number) =>
        $"<invoiceDigest><invoiceNumber>{number}</invoiceNumber><invoiceOperation>CREATE</invoiceOperation><invoiceCategory>NORMAL</invoiceCategory>" +
        "<invoiceIssueDate>2027-03-09</invoiceIssueDate><supplierTaxNumber>22222222</supplierTaxNumber><supplierName>Beszállító Kft.</supplierName>" +
        "<customerTaxNumber>12345678</customerTaxNumber><currency>HUF</currency><invoiceNetAmount>10000.00</invoiceNetAmount><invoiceVatAmount>2700.00</invoiceVatAmount>" +
        "<insDate>2027-03-09T10:00:00.000Z</insDate></invoiceDigest>";

    private static string DataResponse(byte[] invoiceData, bool compressed)
    {
        var bytes = invoiceData;
        if (compressed)
        {
            using var output = new MemoryStream();
            using (var zip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
                zip.Write(invoiceData);
            bytes = output.ToArray();
        }
        return Response("QueryInvoiceDataResponse",
            $"<invoiceDataResult><invoiceData>{Convert.ToBase64String(bytes)}</invoiceData><auditData><insdate>2027-03-09T10:00:00.000Z</insdate>" +
            "<insCusUser>supplier01</insCusUser><source>MGM</source><transactionId>TXSUP</transactionId><index>1</index>" +
            $"<originalRequestVersion>3.0</originalRequestVersion></auditData><compressedContentIndicator>{(compressed ? "true" : "false")}</compressedContentIndicator></invoiceDataResult>");
    }

    private static string TaxpayerResponse() => Response("QueryTaxpayerResponse",
        "<infoDate>2027-03-10T00:00:00.000Z</infoDate><taxpayerValidity>true</taxpayerValidity><taxpayerData>" +
        "<taxpayerName>Tisza Szolgáltató Zrt.</taxpayerName><taxNumberDetail><base:taxpayerId>87654321</base:taxpayerId><base:vatCode>2</base:vatCode>" +
        "<base:countyCode>13</base:countyCode></taxNumberDetail><incorporation>ORGANIZATION</incorporation><taxpayerAddressList><taxpayerAddressItem>" +
        "<taxpayerAddressType>HQ</taxpayerAddressType><taxpayerAddress><base:countryCode>HU</base:countryCode><base:postalCode>6720</base:postalCode>" +
        "<base:city>Szeged</base:city><base:streetName>Petőfi Sándor</base:streetName><base:publicPlaceCategory>utca</base:publicPlaceCategory>" +
        "<base:number>12</base:number></taxpayerAddress></taxpayerAddressItem></taxpayerAddressList></taxpayerData>");
}
