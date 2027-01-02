using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

// The answers follow Dataico's published API description: the invoice object with dian_status, the numbering sync, and the error list DIAN's rules fill.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class DataicoRouteTests : IDisposable
{
    private const string Uuid = "4f0c9d7e-21a8-4b3e-9c55-1f7a2e6b8d90";
    private const string Cufe = "b3f8e1d2c4a5968778695a4b3c2d1e0f9a8b7c6d5e4f30211a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d5e6f7080";

    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task Send_AnAcceptedInvoice_KeepsItsCufeXmlAndPdfAndWatchesRadian()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        var xml = Convert.ToBase64String(Encoding.UTF8.GetBytes("<Invoice>FEHL1287</Invoice>"));
        var fake = new FakeDataico()
            .On("POST /invoices", Answer("DIAN_ACEPTADO", Cufe, extra: new JsonObject
            {
                ["xml"] = xml, ["pdf_url"] = "https://api.dataico.com/files/fehl1287.pdf", ["email_status"] = "CORREO_ENVIADO"
            }))
            .On("GET /files/fehl1287.pdf", "%PDF-1.7");

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Equal((Cufe, Uuid), (result.Ids!.Cufe, result.Ids.DataicoId));
        Assert.Equal(DianHashes.SearchAddress + Cufe, result.Ids.DianQrText);
        Assert.Equal([DataicoRoute.XmlReceipt, DataicoRoute.PdfReceipt], result.Receipts.Select(r => r.Kind));
        Assert.Equal("<Invoice>FEHL1287</Invoice>", Encoding.UTF8.GetString(result.Receipts[0].Content));
        Assert.Equal(DataicoMessages.EmailedToCustomer, result.HistoryText);
        Assert.Equal([DataicoRoute.RadianFollowUp], result.FollowUps);
        var post = fake.To("POST /invoices").Single();
        Assert.Equal(Token, post.Token);
        Assert.Equal("api.dataico.com", post.Uri.Host);
        Assert.Equal(Encoding.UTF8.GetString(submission.File.Content), post.Body);
    }

    [Fact]
    public async Task Send_RejectedForRuleFak55_PointsAtTheCustomersEmail()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        var fake = new FakeDataico().On("POST /invoices", new JsonObject
        {
            ["errors"] = new JsonArray(new JsonObject { ["path"] = new JsonArray("invoice", "customer", "email"), ["error"] = "Regla: FAK55, Rechazo: Correo electrónico no informado" })
        }, HttpStatusCode.BadRequest);

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("FAK55", DataicoMessages.EmailMissing, EInvoiceFieldTarget.Customer, "Email"), (problem.Code, problem.Meaning, problem.Field!.Target, problem.Field.Name));
        Assert.Equal("Regla: FAK55, Rechazo: Correo electrónico no informado", problem.SystemText);
    }

    [Fact]
    public async Task Send_WhileDianHasNotAnswered_KeepsSendingAndAsksAgainInTwoMinutesThenEveryHalfHour()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        var fake = new FakeDataico().On("POST /invoices", Answer("DIAN_PENDIENTE"));

        var soon = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromMinutes(2), Uuid), (soon.Status, soon.CheckAgainAfter, submission.Record.Ids.DataicoId));
        Assert.Null(soon.HistoryText);

        fake.On("GET /invoices/" + Uuid, new JsonObject { ["invoice"] = Answer("DIAN_PENDIENTE") });
        _scope.Clock.Advance(TimeSpan.FromMinutes(15));
        var later = await Route(data, fake, _scope.Clock).PollAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromMinutes(30), DataicoMessages.DianNotAnswering), (later.Status, later.CheckAgainAfter, later.HistoryText));
        Assert.Single(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Send_AfterATryThatReachedDataico_FindsTheDocumentInsteadOfSendingItTwice()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        submission.Record.SentAt = _scope.Clock.Now.UtcDateTime.AddMinutes(-5);
        var fake = new FakeDataico().On("GET /invoices", new JsonObject { ["invoice"] = Answer("DIAN_ACEPTADO", Cufe, extra: BuyerAndLines(submission)) });

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(fake.To("POST /invoices"));
        Assert.Equal("?number=FEHL1287", fake.To("GET /invoices").Single().Uri.Query);
    }

    [Fact]
    public async Task Send_WhenAnotherDocumentHoldsTheNumber_StopsWithoutTakingItsCufe()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        submission.Record.SentAt = _scope.Clock.Now.UtcDateTime.AddMinutes(-5);
        var other = BuyerAndLines(submission);
        other["customer"]!["party_identification"] = "811045390";
        var fake = new FakeDataico().On("GET /invoices", new JsonObject { ["invoice"] = Answer("DIAN_ACEPTADO", Cufe, extra: other) });

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Rejected, "ARGO-CO-CLASH"), (result.Status, Assert.Single(result.Problems).Code));
        Assert.Null(result.Ids?.Cufe);
        Assert.Empty(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Send_OnTheFirstTry_PostsWithoutLookingUpTheNumber()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        submission.Record.SentAt = null;
        var fake = new FakeDataico().On("POST /invoices", Answer("DIAN_ACEPTADO", Cufe));

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.All(fake.To("GET /invoices"), r => Assert.DoesNotContain("number=", r.Uri.Query, StringComparison.Ordinal));
        Assert.NotNull(submission.Record.SentAt);
    }

    [Fact]
    public async Task Send_WhenDataicoIsDownOrUnreachable_TriesAgainLater()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));

        var down = await Route(data, new FakeDataico().On("POST /invoices", "{}", HttpStatusCode.ServiceUnavailable), _scope.Clock).SendAsync(submission, CancellationToken.None);
        var failing = await Route(data, new FakeDataico().On("POST /invoices", "{}", HttpStatusCode.InternalServerError), _scope.Clock).SendAsync(submission, CancellationToken.None);
        var unreachable = await Route(data, new FakeDataico().Fail("POST /invoices"), _scope.Clock).SendAsync(submission, CancellationToken.None);
        var lookupFailing = await Route(data, new FakeDataico().On("GET /invoices", "{}", HttpStatusCode.InternalServerError), _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.WaitingToSend, true, DataicoMessages.Unreachable), (down.Status, down.TryAgain, down.HistoryText));
        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (failing.Status, failing.TryAgain));
        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (unreachable.Status, unreachable.TryAgain));
        // Once a try has gone out, a server error on the lookup is a reason to wait, never a sign the document isn't there.
        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (lookupFailing.Status, lookupFailing.TryAgain));
    }

    [Fact]
    public async Task Send_WithAKeyDataicoRefuses_SaysSoAndWithoutAKeyNeverCalls()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        var refused = await Route(data, new FakeDataico().On("POST /invoices", "{}", HttpStatusCode.Unauthorized), _scope.Clock).SendAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Rejected, DataicoMessages.TokenNotAccepted), (refused.Status, Assert.Single(refused.Problems).Meaning));

        data.Settings.EInvoicing!.Credentials.DataicoToken = " ";
        var fake = new FakeDataico();
        var missing = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);
        Assert.Equal("ARGO-CO-TOKEN", Assert.Single(missing.Problems).Code);
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task FollowUp_ReadsTheCustomersClaimInRadian()
    {
        var data = Company();
        var submission = Submission(data, Fehl1287(data));
        submission.Record.Ids.DataicoId = Uuid;
        submission.Record.Status = EInvoiceStatus.Accepted;
        submission.Record.DecidedAt = _scope.Clock.Now.UtcDateTime;
        var fake = new FakeDataico()
            .On("GET /invoices/" + Uuid, new JsonObject { ["invoice"] = Answer("DIAN_ACEPTADO", Cufe, extra: new JsonObject { ["customer_status"] = "CLIENTE_PENDIENTE" }) })
            .On("GET /invoices/" + Uuid, new JsonObject { ["invoice"] = Answer("DIAN_ACEPTADO", Cufe, extra: new JsonObject { ["customer_status"] = "CLIENTE_RECHAZADO" }) });
        var route = Route(data, fake, _scope.Clock);

        var waiting = await route.FollowUpAsync(submission, DataicoRoute.RadianFollowUp, CancellationToken.None);
        var claimed = await route.FollowUpAsync(submission, DataicoRoute.RadianFollowUp, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, TimeSpan.FromHours(12)), (waiting.Status, waiting.CheckAgainAfter));
        Assert.Equal((EInvoiceStatus.RejectedByCustomer, DataicoMessages.CustomerRejected), (claimed.Status, claimed.HistoryText));
    }

    [Fact]
    public async Task TestConnection_ReadsDiansRangesAndKeepsTheNextNumberOfOneAlreadyThere()
    {
        var data = Company();
        var fake = new FakeDataico()
            .On("GET /numberings/invoice", new JsonObject { ["numberings"] = new JsonArray() })
            .On("POST /numberings/sync_dian/invoice", Numberings("FEHL", "18764083215790", 1, 5000))
            .On("POST /numberings/sync_dian/support-doc", Numberings("DSHL", "18764083299999", 1, 2000));

        var result = await Route(data, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, DataicoMessages.ConnectedWithRanges), (result.Ok, result.Summary));
        var ranges = data.Settings.EInvoicing!.Colombia!.Resolutions;
        var invoices = ranges.Single(r => r.Document == DianResolutionKind.Invoice);
        var support = ranges.Single(r => r.Document == DianResolutionKind.SupportDocument && r.Number == "18764083299999");
        Assert.Equal(46L, ranges.Single(r => r.Document == DianResolutionKind.SupportDocument && r.Number == "18764083216012").Next);
        Assert.Equal((1288L, true, "ab12cd34"), (invoices.Next, invoices.Confirmed, invoices.TechnicalKey));
        // Dataico doesn't say which number comes next, so a new range waits for the business to confirm it.
        Assert.Equal(("18764083299999", (long?)null, false, 2000L, new DateTime(2027, 1, 15), new DateTime(2029, 1, 15)),
            (support.Number, support.Next, support.Confirmed, support.To, support.ValidFrom, support.ValidTo));
    }

    [Fact]
    public void Merge_SuggestsThePastTheHighestNumberIssued_AndKeepsAnExpiredRangeUnderTheSamePrefix()
    {
        var colombia = Company().Settings.EInvoicing!.Colombia!;
        colombia.Resolutions.Clear();
        var body = new JsonObject
        {
            ["numberings"] = new JsonArray(new JsonObject
            {
                ["prefix"] = "FEHL",
                ["dian_resolutions"] = new JsonArray(
                    new JsonObject { ["number"] = "18764000000001", ["start"] = 1, ["end"] = 1000, ["start-date"] = "2025-01-10", ["end-date"] = "2026-01-10" },
                    new JsonObject { ["number"] = "18764083300000", ["start"] = 1001, ["end"] = 3000, ["start-date"] = "2026-02-01" })
            })
        };

        DataicoRoute.MergeResolutions(colombia, DianResolutionKind.Invoice, body, ["FEHL0998", "FEHL1003", "FEHL1004"]);

        var expired = colombia.Resolutions.Single(r => r.Number == "18764000000001");
        var current = colombia.Resolutions.Single(r => r.Number == "18764083300000");
        Assert.Equal((999L, false), (expired.Next, expired.Confirmed));
        Assert.Equal((1005L, false, default(DateTime)), (current.Next, current.Confirmed, current.ValidTo));
        Assert.Equal(current, ColombiaDocuments.ResolutionOf(colombia.Resolutions, DianResolutionKind.Invoice, "FEHL1005", new DateTime(2027, 1, 20)));
    }

    [Fact]
    public async Task TestConnection_SaysWhenTheKeyIsRefusedOrTheAccountIsWrong()
    {
        var data = Company();
        var refused = await Route(data, new FakeDataico().On("GET /numberings/invoice", "{}", HttpStatusCode.Forbidden), _scope.Clock).TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, DataicoMessages.TokenRefused), (refused.Ok, refused.Summary));

        data.Settings.EInvoicing!.Colombia!.AccountId = "hornodelaureles";
        var fake = new FakeDataico();
        var wrong = await Route(data, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, DataicoMessages.AccountWrong), (wrong.Ok, wrong.Summary));
        Assert.Empty(fake.Requests);
    }

    [Theory]
    [InlineData("FAK24", null, EInvoiceFieldTarget.Customer, "TaxNumber")]
    [InlineData("FAJ44b", null, EInvoiceFieldTarget.Settings, "ColombiaLegalName")]
    [InlineData("FAB08a", null, EInvoiceFieldTarget.Settings, "ColombiaResolutions")]
    [InlineData(null, "invoice.items.2.quantity", EInvoiceFieldTarget.Line, "Quantity")]
    [InlineData(null, "customer.city", EInvoiceFieldTarget.Customer, "ColombiaMunicipality")]
    public void ARuleOrPath_NamesTheFieldToChange(string? rule, string? path, EInvoiceFieldTarget target, string name)
    {
        var field = DataicoRoute.FieldOf(rule, path)!;
        Assert.Equal((target, name), (field.Target, field.Name));
    }

    /// <summary>The buyer and lines of the invoice Argo would send, as Dataico gives them back for a document it holds.</summary>
    private static JsonObject BuyerAndLines(EInvoiceSubmission submission)
    {
        var sent = JsonNode.Parse(submission.File.Content)!["invoice"]!;
        return new JsonObject { ["customer"] = sent["customer"]!.DeepClone(), ["items"] = sent["items"]!.DeepClone() };
    }

    private static JsonObject Numberings(string prefix, string number, long from, long to) => new()
    {
        ["numberings"] = new JsonArray(new JsonObject
        {
            ["prefix"] = prefix,
            ["dian_resolutions"] = new JsonArray(new JsonObject
            {
                ["number"] = number, ["start"] = from, ["end"] = to, ["technical-key"] = "ab12cd34", ["start-date"] = "2027-01-15", ["end-date"] = "2029-01-15"
            })
        })
    };
}
