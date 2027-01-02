using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Slovak;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Slovakia.SlovakiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Slovakia;

public sealed class B2BrouterRouteTests
{
    private readonly FakeB2Brouter _fake = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2027, 3, 11, 9, 0, 0, TimeSpan.Zero));

    private static EInvoiceSubmission Submission(Core.Data.CompanyData data, EInvoiceRecord? record = null)
    {
        var document = Document();
        var module = new SlovakiaModule();
        module.Prepare(data, document);
        record ??= Record();
        var file = module.Write(data, document, record);
        return new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-1", Record = record, Document = document, File = file };
    }

    private B2BrouterRoute Route(Core.Data.CompanyData data, TimeProvider? clock = null) => new(Context(data, _fake, clock ?? _clock));

    [Fact]
    public async Task TestConnection_WithASandboxKey_FindsTheCompany_AndItsPlan()
    {
        var data = Company();

        var result = await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal((EInvoiceEnvironment.Test, B2BrouterMessages.ConnectedSandbox, "3 of 24 transactions used"), (result.Environment, result.Summary, result.PlanName));
        Assert.Equal(FakeB2Brouter.AccountId, data.Settings.EInvoicing!.Slovakia!.AccountId);
        var call = Assert.Single(_fake.Calls);
        Assert.Equal(("/accounts", SandboxKey, "2026-06-26"), (call.Path, call.Key, call.Version));
    }

    [Fact]
    public async Task TestConnection_WithALiveKey_ConnectsToTheLiveSystem_AtTheSameAddress()
    {
        var data = Company(LiveKey);

        var result = await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, EInvoiceEnvironment.Production, B2BrouterMessages.ConnectedLive), (result.Ok, result.Environment, result.Summary));
        Assert.All(_fake.Calls, c => Assert.Equal(LiveKey, c.Key));
    }

    [Fact]
    public async Task TestConnection_AfterSwitchingToLive_RefusesTheSandboxKey()
    {
        var data = Company(SandboxKey, EInvoiceEnvironment.Production);

        var result = await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, B2BrouterMessages.SandboxKeyForLive), (result.Ok, result.Summary));
        Assert.Empty(_fake.Calls);
    }

    [Theory]
    [InlineData(FakeB2Brouter.Unauthorized, B2BrouterMessages.KeyRefused)]
    [InlineData(FakeB2Brouter.NotAllowed, B2BrouterMessages.KeyNotAllowed)]
    public async Task TestConnection_ExplainsAKeyB2BrouterRefuses(string answer, string expected)
    {
        _fake.On("GET /accounts", (HttpStatusCode.Unauthorized, answer));

        var result = await Route(Company()).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, expected), (result.Ok, result.Summary));
    }

    [Fact]
    public async Task TestConnection_PicksTheCompanyWithThisIcDph_FromSeveral()
    {
        _fake.On("GET /accounts", FakeB2Brouter.Accounts(FakeB2Brouter.Account("777", "SK2099999803", "11111111"), FakeB2Brouter.Account("888")));
        var data = Company();

        Assert.True((await Route(data).TestConnectionAsync(CancellationToken.None)).Ok);
        Assert.Equal("888", data.Settings.EInvoicing!.Slovakia!.AccountId);

        _fake.On("GET /accounts", FakeB2Brouter.Accounts(FakeB2Brouter.Account("777", "SK2099999803", "11111111"), FakeB2Brouter.Account("778", "SK2099999704", "22222222")));
        var other = Company();
        Assert.Equal(B2BrouterMessages.SeveralCompanies, (await Route(other).TestConnectionAsync(CancellationToken.None)).Summary);
    }

    [Fact]
    public async Task TestConnection_SaysWhenB2BrouterCantBeReached()
    {
        _fake.Down = true;

        var result = await Route(Company()).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, B2BrouterMessages.Unreachable), (result.Ok, result.Summary));
    }

    [Theory]
    [InlineData(SandboxKey, EInvoiceEnvironment.Test, "https://api.b2brouter.net/accounts?limit=500")]
    [InlineData(LiveKey, EInvoiceEnvironment.Production, "https://api.b2brouter.net/accounts?limit=500")]
    [InlineData("stag_abc", EInvoiceEnvironment.Test, "https://api-staging.b2brouter.net/accounts?limit=500")]
    public async Task EachKind_OfKey_GoesToItsAddress(string key, EInvoiceEnvironment environment, string expected)
    {
        var calls = new List<Uri>();
        var data = Company(key, environment);
        var route = new B2BrouterRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Slovakia, new HttpClient(new Recorder(_fake, calls))));

        await route.TestConnectionAsync(CancellationToken.None);

        Assert.Equal(expected, calls.Single().ToString());
    }

    [Fact]
    public async Task Send_ImportsTheUblFile_ThenSendsIt()
    {
        var data = Company();
        var submission = Submission(data);

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Sending, FakeB2Brouter.InvoiceId, B2BrouterMessages.SentToB2Brouter), (result.Status, result.Ids!.B2BrouterId, result.HistoryText));
        Assert.Equal(FakeB2Brouter.InvoiceId, submission.Record.Ids.B2BrouterId);
        var import = Assert.Single(_fake.To("POST /accounts/12345/invoices/import"));
        Assert.Equal("?send_after_import=false&issued=true", import.Query);
        Assert.Equal("application/octet-stream", import.ContentType);
        Assert.Equal(submission.File.Content, import.Body);
        Assert.Single(_fake.To("POST /invoices/send_invoice/" + FakeB2Brouter.InvoiceId));
    }

    [Fact]
    public async Task Send_ImportErrors_AreShownAsB2BroutersRefusal()
    {
        _fake.On("POST /accounts/12345/invoices/import", (HttpStatusCode.Created, FakeB2Brouter.Invoice("new").Replace("\"errors\":[]",
            "\"errors\":[{\"error\":\"[BR-CO-15]-Invoice total amount with VAT (BT-112) = Invoice total amount without VAT (BT-109) + Invoice total VAT amount (BT-110).\"}]")));
        var data = Company();

        var result = await Route(data).SendAsync(Submission(data), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(B2BrouterMessages.FileRefused, problem.Meaning);
        Assert.StartsWith("[BR-CO-15]", problem.SystemText);
        Assert.Empty(_fake.To("POST /invoices/send_invoice/" + FakeB2Brouter.InvoiceId));
    }

    [Fact]
    public async Task Send_AValidationError_KeepsB2BroutersCodeAndWords()
    {
        _fake.On("POST /accounts/12345/invoices/import", (HttpStatusCode.UnprocessableEntity, FakeB2Brouter.Taken));
        var data = Company();

        var result = await Route(data).SendAsync(Submission(data), CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("parameter_taken", "Number has already been taken"), (problem.Code, problem.SystemText));
    }

    [Fact]
    public async Task Send_RateLimitsAndOutages_AreTriedAgain_AndAWrongKeyWaits()
    {
        var data = Company();
        _fake.On("POST /accounts/12345/invoices/import", (HttpStatusCode.TooManyRequests, null));
        var busy = await Route(data).SendAsync(Submission(data), CancellationToken.None);
        _fake.On("POST /accounts/12345/invoices/import", (HttpStatusCode.Unauthorized, FakeB2Brouter.Unauthorized));
        var refused = await Route(data).SendAsync(Submission(data), CancellationToken.None);
        _fake.Down = true;
        var down = await Route(data).SendAsync(Submission(data), CancellationToken.None);

        Assert.True(busy.TryAgain && refused.TryAgain && down.TryAgain);
        Assert.Equal(B2BrouterMessages.KeyRefused, refused.HistoryText);
        Assert.Equal(B2BrouterRoute.CouldNotReach, down.HistoryText);
    }

    [Fact]
    public async Task Send_NeverMixesTheSandboxAndRealInvoices()
    {
        var live = Company(LiveKey, EInvoiceEnvironment.Production);
        var sandbox = Company();

        var testInvoiceWithLiveKey = await Route(live).SendAsync(Submission(live, Record(EInvoiceEnvironment.Test)), CancellationToken.None);
        var realInvoiceWithSandboxKey = await Route(sandbox).SendAsync(Submission(sandbox, Record(EInvoiceEnvironment.Production)), CancellationToken.None);

        Assert.Equal((true, B2BrouterMessages.KeyDoesNotMatch), (testInvoiceWithLiveKey.TryAgain, testInvoiceWithLiveKey.HistoryText));
        Assert.Equal((true, B2BrouterMessages.KeyDoesNotMatch), (realInvoiceWithSandboxKey.TryAgain, realInvoiceWithSandboxKey.HistoryText));
        Assert.Empty(_fake.Calls);
    }

    [Fact]
    public async Task AnOutageAfterTheImport_KeepsTheId_SoTheNextTryReplacesThatCopy()
    {
        var data = Company();
        var submission = Submission(data);
        _fake.On("POST /invoices/send_invoice/" + FakeB2Brouter.InvoiceId, (HttpStatusCode.ServiceUnavailable, null), (HttpStatusCode.NoContent, null));
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("new"));

        var first = await Route(data).SendAsync(submission, CancellationToken.None);
        var second = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.True(first.TryAgain);
        Assert.Equal(FakeB2Brouter.InvoiceId, submission.Record.Ids.B2BrouterId);
        Assert.Equal(EInvoiceStatus.Sending, second.Status);
        Assert.Single(_fake.To("DELETE /invoices/" + FakeB2Brouter.InvoiceId));
        Assert.Equal(2, _fake.To("POST /accounts/12345/invoices/import").Count());
    }

    [Fact]
    public async Task AnInvoiceAlreadyOnItsWay_IsNeverSentTwice()
    {
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(_fake.To("POST /accounts/12345/invoices/import"));
    }

    [Theory]
    [InlineData("new", EInvoiceStatus.Sending)]
    [InlineData("sending", EInvoiceStatus.Sending)]
    [InlineData("sent", EInvoiceStatus.Accepted)]
    [InlineData("registered", EInvoiceStatus.Accepted)]
    [InlineData("paid", EInvoiceStatus.Accepted)]
    [InlineData("refused", EInvoiceStatus.RejectedByCustomer)]
    [InlineData("error", EInvoiceStatus.Rejected)]
    public async Task Poll_ReadsTheInvoicesState(string state, EInvoiceStatus expected)
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice(state));
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal(expected, result.Status);
        if (expected == EInvoiceStatus.Accepted)
            Assert.Equal([B2BrouterRoute.WatchFollowUp], result.FollowUps);
    }

    [Fact]
    public async Task ARefusal_CarriesTheCustomersReason()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("refused",
            ",\"refuse_reason\":\"Incorrect invoice amount\",\"refuse_reason_code\":null").Replace("\"state_reasons\":[]", "\"state_reasons\":[{\"code\":\"PU_ERR\",\"text\":\"Wrong unit price\"}]"));
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        var problem = Assert.Single(result.Problems);
        Assert.Equal((EInvoiceProblemSource.Customer, "PU_ERR", "Incorrect invoice amount", B2BrouterMessages.CustomerRefused),
            (problem.Source, problem.Code, problem.SystemText, problem.Meaning));
    }

    [Fact]
    public async Task ABuyerNotOnPeppol_IsAcceptedButNotDelivered()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("error", ",\"error_code\":\"PEPPOL_NO_RECEIVER\""));
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.AcceptedNotDelivered, B2BrouterMessages.NotOnPeppol), (result.Status, result.HistoryText));
    }

    [Fact]
    public async Task AWrongPeppolAddress_IsExplained()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("error")
            .Replace("\"errors\":[]", "\"errors\":[{\"error\":\"REJ_ADR: Invalid receiver endpoint ID\"}]"));
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        var problem = Assert.Single(result.Problems);
        Assert.Equal(("REJ_ADR", B2BrouterMessages.WrongAddress, "REJ_ADR: Invalid receiver endpoint ID"), (problem.Code, problem.Meaning, problem.SystemText));
    }

    [Fact]
    public async Task AnInvoiceDeletedInB2Brouter_IsShownAsMissing()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, (HttpStatusCode.NotFound, FakeB2Brouter.NotFound));
        var data = Company();
        var submission = Submission(data);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;

        var result = await Route(data).PollAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Rejected, B2BrouterMessages.Missing), (result.Status, result.Problems.Single().Meaning));
    }

    [Fact]
    public async Task TheWatch_NotesTheTaxDataOnce_AndKeepsWatchingForARefusal()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("registered").Replace("\"tax_report_ids\":[]", "\"tax_report_ids\":[901]"));
        _fake.On("GET /tax_reports/901", FakeB2Brouter.TaxReport("registered"));
        var data = Company();
        var submission = Accepted(data);

        var first = await Route(data).FollowUpAsync(submission, B2BrouterRoute.WatchFollowUp, CancellationToken.None);
        submission.Record.Log(_clock.GetUtcNow().UtcDateTime, first.HistoryText!);
        var second = await Route(data).FollowUpAsync(submission, B2BrouterRoute.WatchFollowUp, CancellationToken.None);

        Assert.Equal((B2BrouterMessages.TaxDataReported, TimeSpan.FromHours(6)), (first.HistoryText, first.CheckAgainAfter));
        Assert.Equal(((string?)null, TimeSpan.FromHours(6)), (second.HistoryText, second.CheckAgainAfter));
        Assert.Single(_fake.To("GET /tax_reports/901"));
    }

    [Fact]
    public async Task TheWatch_NotesARefusedTaxDataDocument()
    {
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("registered").Replace("\"tax_report_ids\":[]", "\"tax_report_ids\":[901]"));
        _fake.On("GET /tax_reports/901", FakeB2Brouter.TaxReport("refused", "[{\"code\":\"ibr-tdd-01\",\"description\":\"[BV] Business rule violation\"}]"));
        var data = Company();

        var result = await Route(data).FollowUpAsync(Accepted(data), B2BrouterRoute.WatchFollowUp, CancellationToken.None);

        Assert.Equal(B2BrouterMessages.TaxDataRefused, result.HistoryText);
    }

    [Fact]
    public async Task TheWatch_EndsWhenTheCustomerAccepts_OrAfterThirtyDays()
    {
        var data = Company();
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("accepted"));
        var accepted = await Route(data).FollowUpAsync(Accepted(data), B2BrouterRoute.WatchFollowUp, CancellationToken.None);
        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("sent"));
        var later = new ManualClock(new DateTimeOffset(2027, 4, 12, 9, 0, 0, TimeSpan.Zero));
        var old = await Route(data, later).FollowUpAsync(Accepted(data), B2BrouterRoute.WatchFollowUp, CancellationToken.None);

        Assert.Null(accepted.CheckAgainAfter);
        Assert.Null(old.CheckAgainAfter);
    }

    [Fact]
    public async Task IncomingInvoices_AreFetchedWithTheirFile_AndOnlyOnce()
    {
        var supplier = Document();
        (supplier.Seller, supplier.Buyer) = (supplier.Buyer, supplier.Seller);
        supplier.Seller.Name = "Dodávateľ s.r.o.";
        supplier.Number = "DF-2027-15";
        var ubl = UblWriter.Write(supplier, EInvoiceProfile.PeppolBis);
        _fake.On("GET /accounts/12345/invoices", FakeB2Brouter.Received(("105332", "DF-2027-15"), ("105337", "DF-2027-16")));
        _fake.On("GET /invoices/105332/as/original", Encoding.UTF8.GetString(ubl));
        _fake.On("GET /invoices/105337/as/original", "%PDF-1.7 scanned");
        var data = Company();
        data.Settings.EInvoicing!.Slovakia!.AccountId = FakeB2Brouter.AccountId;
        data.IncomingEInvoices = [new IncomingEInvoice { Country = EInvoiceCountry.Slovakia, SystemId = "105337" }];

        var found = await Route(data).FetchIncomingAsync(new DateTime(2027, 3, 9, 8, 0, 0, DateTimeKind.Utc), CancellationToken.None);

        var item = Assert.Single(found);
        Assert.Equal(("105332", "DF-2027-15", "Dodávateľ s.r.o.", 246m, IncomingEInvoiceStatus.New, EInvoiceSourceFormat.Ubl),
            (item.SystemId, item.Number, item.SupplierName, item.Total, item.Status, item.Format));
        Assert.Equal(ubl, item.File);
        var list = Assert.Single(_fake.To("GET /accounts/12345/invoices"));
        Assert.Contains("type=ReceivedInvoice", list.Query);
        Assert.Contains("updated_at_from=2027-03-08", list.Query);
        Assert.Empty(_fake.To("GET /invoices/105337/as/original"));
    }

    [Fact]
    public async Task AFailedFetch_Throws_SoTheNextOneStartsFromTheSameTime()
    {
        _fake.On("GET /accounts/12345/invoices", (HttpStatusCode.InternalServerError, null));
        var data = Company();
        data.Settings.EInvoicing!.Slovakia!.AccountId = FakeB2Brouter.AccountId;

        await Assert.ThrowsAsync<B2BrouterUnreachableException>(() => Route(data).FetchIncomingAsync(DateTime.UtcNow, CancellationToken.None));
    }

    [Fact]
    public async Task RefusingASuppliersInvoice_TellsB2Brouter()
    {
        _fake.On("POST /invoices/105332/mark_as", FakeB2Brouter.Invoice("refused", id: "105332"));
        var item = new IncomingEInvoice { Country = EInvoiceCountry.Slovakia, SystemId = "105332", Number = "DF-2027-15" };

        var result = await Route(Company()).RejectIncomingAsync(item, "Chýba číslo objednávky", CancellationToken.None);

        Assert.True(result.Ok);
        var body = JsonNode.Parse(Assert.Single(_fake.To("POST /invoices/105332/mark_as")).Text)!;
        Assert.Equal(("refused", "Chýba číslo objednávky"), (body["state"]!.GetValue<string>(), body["reason"]!.GetValue<string>()));
    }

    private static EInvoiceSubmission Accepted(Core.Data.CompanyData data)
    {
        var submission = Submission(data);
        submission.Record.Status = EInvoiceStatus.Accepted;
        submission.Record.SentAt = new DateTime(2027, 3, 10, 9, 5, 0, DateTimeKind.Utc);
        submission.Record.Ids.B2BrouterId = FakeB2Brouter.InvoiceId;
        return submission;
    }

    /// <summary>Notes each address a request went to, then hands it to the fake.</summary>
    private sealed class Recorder(FakeB2Brouter fake, List<Uri> calls) : DelegatingHandler(fake)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            calls.Add(request.RequestUri!);
            return base.SendAsync(request, cancellationToken);
        }
    }
}

[Collection(EInvoicingStaticsCollection.Name)]
public sealed class B2BrouterOutboxTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeB2Brouter _fake = new();

    public B2BrouterOutboxTests() => EInvoicingRelease.Set(EInvoiceCountry.Slovakia, true);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task TheOutbox_SendsDeliversAndWatches_UntilTheCustomerRefuses()
    {
        var data = Company();
        var invoice = Invoice(data);
        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        invoice.Status = Core.Enums.InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();
        var outbox = new EInvoiceOutboxService(_scope.Clock, new HttpClient(_fake));

        await outbox.RunAsync(data);
        Assert.Equal(EInvoiceStatus.Sending, invoice.EInvoice!.Status);

        _scope.Clock.Advance(TimeSpan.FromMinutes(3));
        await outbox.RunAsync(data);
        Assert.Equal(EInvoiceStatus.Accepted, invoice.EInvoice.Status);
        var watch = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceOutboxAction.FollowUp, B2BrouterRoute.WatchFollowUp), (watch.Action, watch.FollowUp));

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);
        Assert.Single(data.EInvoiceOutbox!);

        _fake.On("GET /invoices/" + FakeB2Brouter.InvoiceId, FakeB2Brouter.Invoice("refused", ",\"refuse_reason\":\"Incorrect invoice amount\""));
        _scope.Clock.Advance(TimeSpan.FromHours(7));
        var pass = await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.RejectedByCustomer, invoice.EInvoice.Status);
        Assert.Equal("Incorrect invoice amount", invoice.EInvoice.Problems.Single().SystemText);
        Assert.Equal(EInvoiceStatus.RejectedByCustomer, pass.Rejections.Single().Status);
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == B2BrouterMessages.Delivered);
    }
}
