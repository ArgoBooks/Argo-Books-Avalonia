using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Greece.GreeceTestKit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

// The answers are Invopop's documented job, workspace and workflow shapes, GOBL's IAPR example stamps, and AADE's ResponseDoc and RequestedDoc samples.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class GreeceRouteTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public GreeceRouteTests() => EInvoicingRelease.Set(EInvoiceCountry.Greece, true);

    public void Dispose() => _scope.Dispose();

    private static readonly XNamespace Ecls = MyDataNames.Expenses;

    private static (GreeceRoute Route, EInvoiceSubmission Submission, Core.Data.CompanyData Data) Ready(FakeGreece fake, bool myData = true)
    {
        var data = Company(myData: myData);
        var invoice = Invoice(data);
        data.Invoices.Add(invoice);
        var document = Prepared(data, invoice);
        var record = new EInvoiceRecord { Country = EInvoiceCountry.Greece, Status = EInvoiceStatus.WaitingToSend, Environment = EInvoiceEnvironment.Test };
        var file = new GreeceModule().Write(data, document, record);
        record.File = file.Content;
        var route = (GreeceRoute)new GreeceModule().CreateRoute(Context(data, fake))!;
        return (route, new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document, File = file }, data);
    }

    [Fact]
    public async Task TestConnection_FindsTheSandboxAndTheMyDataWorkflow()
    {
        var fake = new FakeGreece()
            .On("GET /access/v1/workspace", Text("Invopop", "workspace-sandbox.json"))
            .On("GET /transform/v1/workflows", Text("Invopop", "workflows.json"))
            .On("GET /RequestDocs", Text("MyData", "requested-doc-with-continuation-token.xml"));
        var data = Company(keys: false);
        data.Settings.EInvoicing!.Credentials.InvopopApiKey = ApiKey;
        var route = new GreeceModule().CreateRoute(Context(data, fake))!;

        var result = await route.TestConnectionAsync(CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal(EInvoiceEnvironment.Test, result.Environment);
        Assert.Equal(GreekMessages.ConnectedSandbox, result.Summary);
        Assert.Equal(WorkflowId, data.Settings.EInvoicing.Greece!.WorkflowId);
        Assert.All(fake.Requests.Where(r => r.Uri.Host == "api.invopop.com"), r => Assert.Equal("Bearer " + ApiKey, r.Message.Headers.Authorization!.ToString()));
        var myData = fake.To("GET /RequestDocs").Single();
        Assert.Equal("mydataapidev.aade.gr", myData.Uri.Host);
        Assert.Equal(UserId, myData.Message.Headers.GetValues("aade-user-id").Single());
        Assert.Equal(SubscriptionKey, myData.Message.Headers.GetValues("ocp-apim-subscription-key").Single());
        Assert.DoesNotContain(fake.Requests, r => r.Uri.Host == "api.invopop.com" && r.Message.Headers.Contains("ocp-apim-subscription-key"));
    }

    [Fact]
    public async Task TestConnection_SaysWhenTheKeyIsRefusedOrNoWorkflowSendsToMyData()
    {
        var refused = new FakeGreece().On("GET /access/v1/workspace", "{\"key\":\"unauthorized\",\"message\":\"invalid token\"}", HttpStatusCode.Unauthorized);
        var result = await new GreeceModule().CreateRoute(Context(Company(), refused))!.TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, GreekMessages.KeyRefused), (result.Ok, result.Summary));

        var bare = new FakeGreece().On("GET /access/v1/workspace", Text("Invopop", "workspace-sandbox.json")).On("GET /transform/v1/workflows", "{\"list\":[]}");
        result = await new GreeceModule().CreateRoute(Context(Company(), bare))!.TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, GreekMessages.NoWorkflow), (result.Ok, result.Summary));
    }

    [Fact]
    public async Task Send_UploadsTheGoblAndStartsTheJob_ThenPollReadsTheMark()
    {
        var fake = new FakeGreece()
            .On("PUT /silo/v1/entries", "{\"id\":\"x\"}", HttpStatusCode.Created)
            .On("PUT /transform/v1/jobs", Text("Invopop", "job-queued.json"), HttpStatusCode.Accepted)
            .On("GET /transform/v1/jobs", Text("Invopop", "job-queued.json"))
            .On("GET /transform/v1/jobs", Text("Invopop", "job-completed.json"));
        var (route, submission, _) = Ready(fake);

        var sent = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, sent.Status);
        Assert.Equal(GreekMessages.SentToInvopop, sent.HistoryText);
        var entry = JsonNode.Parse(fake.To("PUT /silo/v1/entries").Single().Body)!;
        Assert.Equal("EL", (string?)entry["data"]!["$regime"]);
        Assert.EndsWith(submission.Record.Ids.InvopopId!, fake.To("PUT /silo/v1/entries").Single().Uri.AbsolutePath);
        var job = JsonNode.Parse(fake.To("PUT /transform/v1/jobs").Single().Body)!;
        Assert.Equal((WorkflowId, submission.Record.Ids.InvopopId), ((string?)job["workflow_id"], (string?)job["silo_entry_id"]));

        var waiting = await route.PollAsync(submission, CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Sending, waiting.Status);

        var done = await route.PollAsync(submission, CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Accepted, done.Status);
        Assert.Equal(Mark, done.Ids!.Mark);
        Assert.Equal("EB1CF2137764B0D534885F361365C39A32C0205A", done.Ids.Uid);
        Assert.Equal("792F62ADE1B5E4CCBC8FFA787258CC68E90B817B", done.Ids.AuthenticationCode);
        Assert.Equal("https://test.vs.gr/iv/invoice/10cc0a7d90a1c9470190a634ec19073e", done.Ids.QrUrl);
        Assert.StartsWith("ΙΛΥΔΑ ΠΛΗΡΟΦΟΡΙΚΗ Α.Ε.", done.Ids.ProviderName);
        Assert.Equal([GreeceRoute.IncomeClassification], done.FollowUps);
        Assert.Equal("GOBL", Assert.Single(done.Receipts).Kind);
        Assert.All(fake.Requests, r => Assert.Equal("api.invopop.com", r.Uri.Host));
    }

    [Fact]
    public async Task WithoutMyDataKeys_NoIncomeClassificationFollows()
    {
        var fake = new FakeGreece()
            .On("PUT /silo/v1/entries", "{}", HttpStatusCode.Created)
            .On("PUT /transform/v1/jobs", Text("Invopop", "job-completed.json"));
        var (route, submission, _) = Ready(fake, myData: false);

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(result.FollowUps);
    }

    [Fact]
    public async Task AnEntryOrJobAlreadyThere_IsCarriedOn()
    {
        var fake = new FakeGreece()
            .On("PUT /silo/v1/entries", "{\"key\":\"conflict\",\"message\":\"id already used\"}", HttpStatusCode.Conflict)
            .On("PUT /transform/v1/jobs", "{\"key\":\"conflict\",\"message\":\"id already used\"}", HttpStatusCode.Conflict);
        var (route, submission, _) = Ready(fake);

        Assert.Equal(EInvoiceStatus.Sending, (await route.SendAsync(submission, CancellationToken.None)).Status);
    }

    [Fact]
    public async Task AValidationError_IsRejectedWithInvopopsMessage()
    {
        var fake = new FakeGreece().On("PUT /silo/v1/entries", Text("Invopop", "error-validation.json"), HttpStatusCode.UnprocessableEntity);
        var (route, submission, _) = Ready(fake);

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(GreekMessages.Validation, problem.Meaning);
        Assert.Contains("tax_id", problem.SystemText);
        Assert.Empty(fake.To("PUT /transform/v1/jobs"));
    }

    [Fact]
    public async Task ARefusedJob_IsRejectedInPlainWords()
    {
        var fake = new FakeGreece()
            .On("PUT /silo/v1/entries", "{}", HttpStatusCode.Created)
            .On("PUT /transform/v1/jobs", Text("Invopop", "job-refused.json"));
        var (route, submission, _) = Ready(fake);

        var result = await route.SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(("238", GreekMessages.WrongDate), (problem.Code, problem.Meaning));
        Assert.Contains("IssueDate is invalid", problem.SystemText);
    }

    [Fact]
    public async Task ACreditNoteSentBeforeTheOriginalIsRecorded_IsSentAgainLater()
    {
        var fake = new FakeGreece()
            .On("GET /transform/v1/jobs", Text("Invopop", "job-original-not-ready.json"))
            .On("PUT /transform/v1/jobs", Text("Invopop", "job-queued.json"), HttpStatusCode.Accepted);
        var (route, submission, _) = Ready(fake);
        submission.Record.Ids.InvopopJobId = Guid.NewGuid().ToString();
        submission.Record.SentAt = IssueDay.AddHours(9);

        var result = await route.PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Sending, result.Status);
        Assert.Equal(GreekMessages.OriginalNotReady, result.HistoryText);
        Assert.Equal(TimeSpan.FromMinutes(30), result.CheckAgainAfter);
        Assert.NotEqual(submission.Record.Ids.InvopopJobId, result.Ids!.InvopopJobId);
        Assert.Single(fake.To("PUT /transform/v1/jobs"));
    }

    [Fact]
    public async Task TheIncomeClassification_FollowsTheMarkOnMyDatasErpChannel()
    {
        var fake = new FakeGreece().On("POST /SendIncomeClassification", Text("MyData", "classification-success.xml"));
        var (route, submission, _) = Ready(fake);
        submission.Record.Ids.Mark = Mark;
        submission.Record.Status = EInvoiceStatus.Accepted;

        var result = await route.FollowUpAsync(submission, GreeceRoute.IncomeClassification, CancellationToken.None);

        Assert.Equal(GreekMessages.IncomeClassified, result.HistoryText);
        var call = fake.To("POST /SendIncomeClassification").Single();
        Assert.Equal("https://mydataapidev.aade.gr/SendIncomeClassification", call.Uri.ToString());
        Assert.Equal(UserId, call.Message.Headers.GetValues("aade-user-id").Single());
        var body = Encoding.UTF8.GetBytes(call.Body);
        AssertValid(body);
        Assert.Contains("<invoiceMark>" + Mark + "</invoiceMark>", call.Body);
        Assert.Contains("E3_561_001", call.Body);
    }

    [Fact]
    public async Task InProduction_MyDataIsCalledOnItsLiveAddress()
    {
        var fake = new FakeGreece().On("POST /SendIncomeClassification", Text("MyData", "classification-success.xml"));
        var (_, submission, data) = Ready(fake);
        data.Settings.EInvoicing!.Greece!.Environment = EInvoiceEnvironment.Production;
        submission.Record.Ids.Mark = Mark;
        var route = new GreeceModule().CreateRoute(Context(data, fake))!;

        await route.FollowUpAsync(submission, GreeceRoute.IncomeClassification, CancellationToken.None);

        Assert.Equal("https://mydatapi.aade.gr/myDATA/SendIncomeClassification", fake.Requests.Single().Uri.ToString());
    }

    [Fact]
    public async Task FetchIncoming_PagesThroughRequestDocs()
    {
        var fake = new FakeGreece()
            .On("GET /RequestDocs", Text("MyData", "requested-doc-with-continuation-token.xml"))
            .On("GET /RequestDocs", Text("MyData", "request-doc-response.xml"));
        var data = Company();
        var route = new GreeceModule().CreateRoute(Context(data, fake))!;

        var found = await route.FetchIncomingAsync(new DateTime(2027, 2, 8), CancellationToken.None);

        var item = Assert.Single(found);
        Assert.Equal(("400009898954545", "EL888888888", EInvoiceSourceFormat.MyData), (item.SystemId, item.SupplierTaxId, item.Format));
        Assert.Equal(6000m, item.Total);
        Assert.NotNull(IncomingEInvoices.Read(item));
        var calls = fake.To("GET /RequestDocs").ToList();
        Assert.Contains("mark=0", calls[0].Uri.Query);
        Assert.Contains("dateFrom=08%2F02%2F2027", calls[0].Uri.Query);
        Assert.Contains("nextPartitionKey=78A4SD5FG5GH55W5DFV5HJN5", calls[1].Uri.Query);
        Assert.Equal("800000165789544", data.Settings.EInvoicing!.Greece!.LastIncomingMark);
    }

    [Fact]
    public async Task ASupplierInvoice_IsRejectedWithTransactionMode1()
    {
        var fake = new FakeGreece().On("POST /SendExpensesClassification", Text("MyData", "classification-success.xml"));
        var data = Company();
        var route = (IEInvoiceRejectsIncoming)new GreeceModule().CreateRoute(Context(data, fake))!;

        var result = await route.RejectIncomingAsync(new IncomingEInvoice { Country = EInvoiceCountry.Greece, SystemId = "400009898954545" }, "Wrong price", CancellationToken.None);

        Assert.True(result.Ok);
        var body = fake.Requests.Single().Body;
        AssertValid(Encoding.UTF8.GetBytes(body));
        var classification = XDocument.Parse(body).Root!.Element(Ecls + "expensesInvoiceClassification")!;
        Assert.Equal(("400009898954545", "1"), (classification.Element(Ecls + "invoiceMark")!.Value, classification.Element(Ecls + "transactionMode")!.Value));
    }

    [Fact]
    public async Task ASupplierInvoice_IsClassifiedAsAnExpenseLineByLine()
    {
        var fake = new FakeGreece().On("POST /SendExpensesClassification", Text("MyData", "classification-success.xml"));
        var data = Company();
        var (invoices, _) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "request-doc-response.xml")));
        var item = new IncomingEInvoice { Country = EInvoiceCountry.Greece, SystemId = invoices[0].Mark, File = invoices[0].File, ClassificationPending = true };
        data.IncomingEInvoices = [item];

        var result = await GreekExpenses.ClassifyAsync(data, item, fake.Client());

        Assert.True(result!.Ok);
        Assert.False(item.ClassificationPending);
        Assert.Equal("400001932212999", item.ClassificationMark);
        var call = fake.Requests.Single();
        Assert.Null(call.Uri.Query is { Length: > 0 } q ? q : null);
        AssertValid(Encoding.UTF8.GetBytes(call.Body));
        var data2 = XDocument.Parse(call.Body).Descendants(Ecls + "expensesClassificationDetailData").ToList();
        Assert.Equal(("E3_102_001", "category2_1", "5000.00"), (data2[0].Element(Ecls + "classificationType")!.Value, data2[0].Element(Ecls + "classificationCategory")!.Value,
            data2[0].Element(Ecls + "amount")!.Value));
        Assert.Equal(("VAT_361", "1200.00", "1"), (data2[1].Element(Ecls + "classificationType")!.Value, data2[1].Element(Ecls + "vatAmount")!.Value,
            data2[1].Element(Ecls + "vatCategory")!.Value));
    }

    [Fact]
    public async Task AnExpenseTypeThatDoesntFit_TakesTheClosestThatDoes()
    {
        var fake = new FakeGreece().On("POST /SendExpensesClassification", Text("MyData", "classification-success.xml"));
        var data = Company();
        data.Settings.EInvoicing!.Greece!.ExpenseType = "E3_102_005";
        var (invoices, _) = MyDataReader.Requested(File.ReadAllBytes(Fixture("MyData", "request-doc-response.xml")));
        var item = new IncomingEInvoice { Country = EInvoiceCountry.Greece, SystemId = invoices[0].Mark, File = invoices[0].File };

        await GreekExpenses.ClassifyAsync(data, item, fake.Client());

        Assert.Contains("<classificationType>E3_102_001</classificationType>", fake.Requests.Single().Body);
    }

    [Fact]
    public async Task RefusedMyDataKeys_AreSaidPlainly()
    {
        var fake = new FakeGreece().On("POST /SendExpensesClassification", "{\"statusCode\":401,\"message\":\"Access denied due to invalid subscription key.\"}", HttpStatusCode.Unauthorized);
        var route = (IEInvoiceRejectsIncoming)new GreeceModule().CreateRoute(Context(Company(), fake))!;

        var result = await route.RejectIncomingAsync(new IncomingEInvoice { SystemId = "400009898954545" }, "No", CancellationToken.None);

        Assert.Equal((false, GreekMessages.MyDataKeysRefused), (result.Ok, result.Summary));
    }

    [Fact]
    public async Task AnOutage_IsTriedAgain()
    {
        var fake = new FakeGreece().On("PUT /silo/v1/entries", "{}", HttpStatusCode.ServiceUnavailable);
        var (route, submission, _) = Ready(fake);

        await Assert.ThrowsAsync<GreekTransportException>(() => route.SendAsync(submission, CancellationToken.None));
    }
}
