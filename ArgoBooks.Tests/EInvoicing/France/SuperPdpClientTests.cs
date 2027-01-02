using System.Net;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>The Super PDP client against the answers of its OpenAPI 1.45.0.beta: the token, its renewal, refused credentials and the EU proxy.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SuperPdpClientTests : IDisposable
{
    private const string Api = "api.superpdp.tech";
    private const string Proxy = "euproxy.superpdp.tech";
    private const string Token = "{\"access_token\":\"tok-1\",\"token_type\":\"Bearer\",\"expires_in\":1800}";
    private const string Pending = "{\"company_verification_status\":\"pending\"}";

    private readonly EInvoicingScope _scope = new();
    private readonly FakeSuperPdpHttp _http = new();
    private readonly CompanyData _data = FrenchKit.Company();

    public SuperPdpClientTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.France, true);
        SuperPdpClient.ForgetTokens();
    }

    public void Dispose()
    {
        SuperPdpClient.ForgetTokens();
        FrenchPlatformApis.Override = null;
        _scope.Dispose();
    }

    private IFrenchPlatformApi Platform() => FrenchPlatformApis.For(EInvoiceRouteContext.For(_data, EInvoiceCountry.France, new HttpClient(_http), _scope.Clock))!;

    [Fact]
    public async Task TheTokenIsAskedForOnce_WithTheClientCredentials_AndSentAsBearer()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.OK, Token);
        _http.On($"GET {Api} /v1.beta/oauth2_sessions/me", HttpStatusCode.OK, Pending);

        var first = await Platform().AccountAsync(CancellationToken.None);
        var second = await Platform().AccountAsync(CancellationToken.None);

        Assert.Equal((FrenchVerification.Pending, FrenchVerification.Pending), (first.Value!.Verification, second.Value!.Verification));
        var token = Assert.Single(_http.Requests, r => r.Url.AbsolutePath == "/oauth2/token");
        Assert.Contains("grant_type=client_credentials", token.Body);
        Assert.Contains("client_id=app_test", token.Body);
        Assert.All(_http.Requests.Where(r => r.Url.AbsolutePath != "/oauth2/token"), r => Assert.Equal("Bearer tok-1", r.Auth));
    }

    [Fact]
    public async Task ATokenTheApiNoLongerTakes_IsRenewedOnce()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.OK, Token);
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.OK, "{\"access_token\":\"tok-2\",\"expires_in\":1800}");
        _http.On($"GET {Api} /v1.beta/oauth2_sessions/me", HttpStatusCode.Unauthorized, "{\"message\":\"token expired\"}");
        _http.On($"GET {Api} /v1.beta/oauth2_sessions/me", HttpStatusCode.OK, Pending);

        var account = await Platform().AccountAsync(CancellationToken.None);

        Assert.True(account.Ok);
        Assert.Equal(2, _http.Requests.Count(r => r.Url.AbsolutePath == "/oauth2/token"));
        Assert.Equal("Bearer tok-2", _http.Requests[^1].Auth);
    }

    [Fact]
    public async Task ACredentialTheTokenRouteRefuses_IsReportedAsTheCredentials()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.BadRequest, "{\"error\":\"invalid_client\",\"error_description\":\"Client authentication failed\"}");

        var account = await Platform().AccountAsync(CancellationToken.None);

        Assert.Equal(FrenchCallOutcome.Credentials, account.Outcome);
        Assert.Equal(FrenchPlatformMessages.CredentialsRefused, FrenchPlatformMessages.For(account));
    }

    [Fact]
    public async Task AnAddressOutsideTheEu_GoesThroughTheProxy_AndStaysThere()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.Forbidden);
        _http.On($"POST {Proxy} /oauth2/token", HttpStatusCode.OK, Token);
        _http.On($"GET {Proxy} /v1.beta/oauth2_sessions/me", HttpStatusCode.OK, Pending);

        var account = await Platform().AccountAsync(CancellationToken.None);

        Assert.True(account.Ok);
        Assert.True(FrenchKit.Settings(_data).ViaEuProxy);
        Assert.Equal([Api, Proxy, Proxy], _http.Requests.Select(r => r.Url.Host));
    }

    [Fact]
    public async Task TheDirectoryLookup_NeedsNoToken_AndReadsEachAddress()
    {
        _http.On($"GET {Api} /v1.beta/french_directory/entries", HttpStatusCode.OK, """
            {"data":[{"identifier":"534072194","is_active":true,"company":{"number":"534072194","formal_name":"HOTELS PRESQU'ILE SAS","address":"31 boulevard Voltaire","postcode":"75011","city":"Paris","country":"FR"}},
                     {"identifier":"534072194_53407219400044","is_active":true,"company":{"formal_name":"HOTELS PRESQU'ILE SAS","postcode":"69002","city":"Lyon"}}]}
            """);

        FrenchPlatformApis.Override = context => new SuperPdpApi(EInvoiceRouteContext.For(context.Company, EInvoiceCountry.France, new HttpClient(_http), _scope.Clock), FrenchKit.Settings(_data));

        var found = await FrenchPlatformActions.LookUpAsync(_data, "534072194");

        Assert.Equal(["534072194", "534072194_53407219400044"], found.Select(e => e.Identifier));
        Assert.All(found, e => Assert.True(e.IsActive));
        var request = Assert.Single(_http.Requests);
        Assert.Null(request.Auth);
        Assert.Equal("?number=534072194", request.Url.Query);
    }

    [Fact]
    public async Task ASentFile_IsLookedForMonthByMonth_FromTheDayItCouldFirstHaveGone()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.OK, Token);
        _http.On($"GET {Api} /v1.beta/invoices", HttpStatusCode.OK, """{"data":[{"id":"40001","external_id":"argo-FA-2027-0101-aa","created_at":"2027-02-21T09:00:00Z"}],"has_after":true}""");
        _http.On($"GET {Api} /v1.beta/invoices", HttpStatusCode.OK, """{"data":[{"id":"40002","external_id":"argo-FA-2027-0102-bb","created_at":"2027-02-27T09:00:00Z"}],"has_after":false}""");
        _http.On($"GET {Api} /v1.beta/invoices", HttpStatusCode.OK, """
            {"data":[{"id":"40107","external_id":"argo-FA-2027-0305-cc","created_at":"2027-03-09T09:00:00Z",
                      "events":[{"id":"e1","invoice_id":"40107","status_code":"fr:200","created_at":"2027-03-09T09:00:00Z"}]}],"has_after":false}
            """);

        var found = await Platform().FindSentAsync("argo-FA-2027-0305-cc", new DateTime(2027, 2, 20), CancellationToken.None);

        Assert.Equal(("40107", 200), (found.Value!.Id, Assert.Single(found.Value.Events).Code));
        var searches = _http.Requests.Where(r => r.Url.AbsolutePath == "/v1.beta/invoices").Select(r => r.Url.Query).ToList();
        Assert.Equal(3, searches.Count);
        Assert.Contains("date=2027-02", searches[0]);
        Assert.Contains("date=2027-02", searches[1]);
        Assert.Contains("starting_after_id=40001", searches[1]);
        Assert.Contains("date=2027-03", searches[2]);
        Assert.All(searches, q => Assert.Contains("direction=out", q));
    }

    [Fact]
    public async Task AFileNotOnThePlatform_IsNotFound_AfterTheLastMonth()
    {
        _http.On($"POST {Api} /oauth2/token", HttpStatusCode.OK, Token);
        _http.On($"GET {Api} /v1.beta/invoices", HttpStatusCode.OK, """{"data":[],"has_after":false}""");

        var found = await Platform().FindSentAsync("argo-FA-2027-0305-cc", new DateTime(2027, 3, 8), CancellationToken.None);

        Assert.True(found.Ok);
        Assert.Null(found.Value);
        Assert.Single(_http.Requests, r => r.Url.AbsolutePath == "/v1.beta/invoices");
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, FrenchCallOutcome.NotVerified)]
    [InlineData(HttpStatusCode.NotFound, FrenchCallOutcome.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests, FrenchCallOutcome.Busy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, FrenchCallOutcome.Busy)]
    [InlineData(HttpStatusCode.BadRequest, FrenchCallOutcome.Refused)]
    [InlineData(HttpStatusCode.UnprocessableEntity, FrenchCallOutcome.Refused)]
    public void EachAnswer_MeansWhatTheRouteActsOn(HttpStatusCode status, FrenchCallOutcome outcome) =>
        Assert.Equal(outcome, SuperPdpApi.OutcomeOf(new SuperPdpAnswer(status, null, [])));

    [Fact]
    public void AnEncaissee_CarriesTheAmountAtEachRate_AsReportedData()
    {
        var status = new FrenchStatusEvent
        {
            Code = FrenchStatuses.Cashed, At = new DateTime(2027, 10, 18, 16, 20, 0), Amount = 4116m,
            ByRate = [new FrenchRateAmount { Rate = 20m, Amount = 4116m }]
        };

        var body = SuperPdpApi.StatusBody(FrenchKit.PlatformInvoiceId, status, "EUR");

        Assert.Equal(48213L, body["invoice_id"]!.GetValue<long>());
        Assert.Equal("fr:212", body["status_code"]!.GetValue<string>());
        var reported = Assert.Single(body["details"]![0]!["reported_data"]!.AsArray())!;
        Assert.Equal(("MEN", "4116.00", "EUR", "20.0", "2027-10-18"),
            (Text(reported, "type_code"), Text(reported, "amount"), Text(reported, "currency_code"), Text(reported, "value_percent"), Text(reported, "date")));
    }

    [Fact]
    public void ARefusal_CarriesItsReasonCode_AndTheBuyersNote()
    {
        var status = new FrenchStatusEvent { Code = FrenchStatuses.Refused, At = new DateTime(2027, 10, 19), ReasonCode = "DOUBLON", Note = " Déjà reçue sous DS-27-10431 " };

        var detail = SuperPdpApi.StatusBody("77310", status, "EUR")["details"]![0]!;

        Assert.Equal("DOUBLON", Text(detail, "reason"));
        Assert.Equal("Déjà reçue sous DS-27-10431", detail["notes"]![0]!["contents"]![0]!["content"]!.GetValue<string>());
        Assert.Null(detail["reported_data"]);
    }

    [Fact]
    public void AnEventOfTheFeed_IsReadAsTheOfficialStatus_AndARefusalBeforeSendingAsRejetee()
    {
        var cashed = SuperPdpApi.Event(Node("""
            {"id":901,"invoice_id":48213,"status_code":"fr:212","created_at":"2027-10-18T14:20:00Z",
             "details":[{"reported_data":[{"type_code":"MEN","amount":"4116.00","currency_code":"EUR","value_percent":"20.0","date":"2027-10-18"}]}]}
            """));
        var invalid = SuperPdpApi.Event(Node("""{"id":902,"invoice_id":48214,"status_code":"api:invalid","status_text":"BR-FR-12 le SIREN de l'acheteur manque","created_at":"2027-10-18T14:21:00Z"}"""));

        Assert.Equal(("901", "48213", 212, 4116m), (cashed.Id, cashed.InvoiceId, cashed.Code, cashed.Amount));
        Assert.Equal((20m, 4116m), (Assert.Single(cashed.ByRate!).Rate, cashed.ByRate![0].Amount));
        Assert.Equal(new DateTime(2027, 10, 18, 14, 20, 0, DateTimeKind.Utc), cashed.At);
        Assert.Equal((FrenchStatuses.Rejected, "BR-FR-12 le SIREN de l'acheteur manque"), (invalid.Code, invalid.Text));
    }

    [Theory]
    [InlineData("ppf:ereporting-ack", FrenchReportState.Accepted)]
    [InlineData("ppf:ereporting-rejected", FrenchReportState.Rejected)]
    [InlineData("ppf:ereporting", FrenchReportState.Sent)]
    public void ADeclaration_StandsWhereItsLastAnswerPutsIt(string last, FrenchReportState state)
    {
        var declaration = SuperPdpApi.Declaration((JsonObject)Node($$"""
            {"id":77,"kind":"transaction","start_period":"2027-10-01","end_period":"2027-10-10","role_code":"SE",
             "events":[{"status_code":"ppf:ereporting","created_at":"2027-10-11T06:00:00Z"},{"status_code":"{{last}}","created_at":"2027-10-12T09:30:00Z"}]}
            """))!;

        Assert.Equal(("77", FrenchReportKind.Transactions, new DateOnly(2027, 10, 1), state), (declaration.Id, declaration.Kind, declaration.From, declaration.State));
    }

    [Fact]
    public void HouseholdSales_GoAsOneTransactionADay_WithASubtotalForEachRate()
    {
        var period = FrenchReportCalendar.For(FrenchVatRegime.MonthlyReal, FrenchReportKind.Transactions, new DateOnly(2027, 10, 1));
        var report = new FrenchTransactionReport { Period = period };
        report.Households.Add(new FrenchDayTotal(new DateOnly(2027, 10, 2), FrenchReportCategories.Services, 10m, 285m, 28.50m, 1));
        report.Households.Add(new FrenchDayTotal(new DateOnly(2027, 10, 2), FrenchReportCategories.Services, 20m, 180m, 36m, 2));

        var body = Assert.Single(SuperPdpApi.TransactionsBody(report))!;

        Assert.Equal(("argo-b2c-20271002-TPS1", "2027-10-02", "TPS1", "465.00", "64.50"),
            (Text(body, "external_id"), Text(body, "date"), Text(body, "category_code"), Text(body, "tax_exclusive_amount"), Text(body, "tax_total")));
        Assert.Equal(["10.0", "20.0"], body["tax_subtotals"]!.AsArray().Select(s => Text(s!, "tax_percent")));
        Assert.Equal((new DateOnly(2027, 10, 10), new DateOnly(2027, 10, 11), new DateOnly(2027, 10, 20)), (period.To, period.Opens, period.Due));
    }

    private static JsonObject Node(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static string? Text(JsonNode node, string name) => node[name]?.GetValue<string>();
}
