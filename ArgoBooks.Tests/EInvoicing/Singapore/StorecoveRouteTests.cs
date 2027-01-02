using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Singapore;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Singapore;

/// <summary>InvoiceNow through the café's own Storecove account, against answers shaped as Storecove's API reference (v2) gives them.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class StorecoveRouteTests : IDisposable
{
    private const string Key = "sc-test-key";
    private const string EntityId = "318224";
    private const string Uen = "202415877K";
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("SG");

    private readonly FakeStorecove _fake = new();
    private readonly ManualClock _clock = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly bool _ready = SgPhRelease.Ready;

    public StorecoveRouteTests() => SgPhRelease.Ready = true;

    public void Dispose() => SgPhRelease.Ready = _ready;

    [Fact]
    public async Task TestConnection_MakesTheCompanyAtStorecove_AndAsksTheCorppassAdminToAuthoriseThePeppolId()
    {
        var data = Cafe(entityId: null, peppolIdActive: false);
        _fake.On("POST /legal_entities", (HttpStatusCode.OK, """{"id":318224,"party_name":"Moh Guan Coffee Pte. Ltd.","peppol_identifiers":[]}"""));
        _fake.On($"POST /legal_entities/{EntityId}/peppol_identifiers",
            (HttpStatusCode.OK, """{"identifier":"SGUEN202415877K","scheme":"SG:UEN","superscheme":"iso6523-actorid-upis","corppass":{"status":"corppass_initiated"}}"""));

        var result = await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, StorecoveMessages.AdminAsked), (result.Ok, result.Summary));
        var singapore = data.Settings.EInvoicing!.Singapore!;
        Assert.Equal((EntityId, false), (singapore.LegalEntityId, singapore.PeppolIdActive));
        var entity = _fake.Body("POST /legal_entities");
        Assert.Equal(("Moh Guan Coffee Pte. Ltd.", "1 Seng Poh Road", "168890", "SG", true), ((string?)entity["party_name"], (string?)entity["line1"],
            (string?)entity["zip"], (string?)entity["country"], (bool?)entity["acts_as_receiver"]));
        var identifier = _fake.Body($"POST /legal_entities/{EntityId}/peppol_identifiers");
        Assert.Equal(("SGUEN202415877K", "SG:UEN", "corppass_flow_email", "Tan Mei Ling", "meiling@mohguan.sg"),
            ((string?)identifier["identifier"], (string?)identifier["scheme"], (string?)identifier["corppass"]?["flow_type"],
                (string?)identifier["corppass"]?["signer_name"], (string?)identifier["corppass"]?["signer_email"]));
        Assert.All(_fake.Calls, c => Assert.Equal("Bearer " + Key, c.Authorization));
    }

    [Fact]
    public async Task TestConnection_OnceThePeppolIdIsAuthorised_IsConnected_AndAsksOnceForTheIrasAuthorisation()
    {
        var data = Cafe(peppolIdActive: false, authorisedOn: null);
        _fake.On($"GET /legal_entities/{EntityId}", Entity("corppass_succeeded"));
        _fake.On($"POST /legal_entities/{EntityId}/c5/iras/email/activate", (HttpStatusCode.NoContent, null));

        var result = await Route(data).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, StorecoveMessages.ConnectedIrasAsked), (result.Ok, result.Summary));
        var singapore = data.Settings.EInvoicing!.Singapore!;
        Assert.True(singapore.PeppolIdActive);
        Assert.NotNull(singapore.IrasRequestedOn);
        var c5 = _fake.Body($"POST /legal_entities/{EntityId}/c5/iras/email/activate");
        Assert.Equal(("meiling@mohguan.sg", "Tan Mei Ling", "SGUEN202415877K", "SG:UEN"),
            ((string?)c5["email"], (string?)c5["name"], (string?)c5["identifier"], (string?)c5["scheme"]));

        Assert.Equal(StorecoveMessages.Connected, (await Route(data).TestConnectionAsync(CancellationToken.None)).Summary);
        Assert.Single(_fake.Calls, c => c.Path.EndsWith("/activate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TestConnection_ExplainsARefusedKey_AndAnOutage()
    {
        _fake.On($"GET /legal_entities/{EntityId}", (HttpStatusCode.Unauthorized, """{"message":"Unauthorized"}"""));
        Assert.Equal((false, StorecoveMessages.KeyRefused), Outcome(await Route(Cafe()).TestConnectionAsync(CancellationToken.None)));

        _fake.Down = true;
        Assert.Equal((false, StorecoveMessages.Unreachable), Outcome(await Route(Cafe()).TestConnectionAsync(CancellationToken.None)));
    }

    [Fact]
    public async Task Send_PostsThePintSgFile_ToTheCustomersPeppolId_AndKeepsStorecovesId()
    {
        var data = Cafe();
        var submission = Submission();

        var result = await Route(data).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Sending, StorecoveMessages.SentToStorecove, "sub-1"), (result.Status, result.HistoryText, result.Ids!.AccessPointId));
        Assert.Equal("sub-1", submission.Record.Ids.AccessPointId);
        var body = _fake.Body("POST /document_submissions");
        Assert.Equal(318224L, (long?)body["legalEntityId"]);
        Assert.Equal("7d5f8d9e-0000-4000-8000-000000000035", (string?)body["idempotencyGuid"]);
        Assert.Equal(("SG:UEN", "SGUEN201933614M"), ((string?)body["routing"]!["eIdentifiers"]![0]!["scheme"], (string?)body["routing"]!["eIdentifiers"]![0]!["id"]));
        Assert.Equal(("invoice", "ubl"), ((string?)body["document"]!["documentType"], (string?)body["document"]!["rawDocumentData"]!["parseStrategy"]));
        Assert.Equal(submission.File.Content, Convert.FromBase64String((string)body["document"]!["rawDocumentData"]!["document"]!));
    }

    [Fact]
    public async Task Send_WaitsForThePeppolId_AndExplainsAFileStorecoveRefuses()
    {
        var waiting = await Route(Cafe(peppolIdActive: false)).SendAsync(Submission(), CancellationToken.None);
        Assert.Equal((EInvoiceStatus.WaitingToSend, StorecoveMessages.WaitingForPeppolId), (waiting.Status, waiting.HistoryText));
        Assert.Empty(_fake.Calls);

        _fake.On("POST /document_submissions", (HttpStatusCode.UnprocessableEntity,
            """[{"source":"document.invoice.accountingCustomerParty","details":"The receiver is not registered for this document type"}]"""));
        var refused = await Route(Cafe()).SendAsync(Submission(), CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Rejected, refused.Status);
        var problem = Assert.Single(refused.Problems);
        Assert.Equal(("document.invoice.accountingCustomerParty", "The receiver is not registered for this document type", StorecoveMessages.FileRefused),
            (problem.Code, problem.SystemText, problem.Meaning));
    }

    [Fact]
    public async Task Poll_DeliveryEvidenceMeansDelivered_AndIrasIsWatchedUntilItAnswers()
    {
        var data = Cafe();
        var submission = Submission("sub-1");
        _fake.On("GET /document_submissions/sub-1/evidence/sending", (HttpStatusCode.NotFound, null), (HttpStatusCode.OK, Evidence()));

        var first = await Route(data).PollAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromMinutes(1)), (first.Status, first.CheckAgainAfter));

        var second = await Route(data).PollAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Accepted, StorecoveMessages.Delivered), (second.Status, second.HistoryText));
        Assert.Equal([StorecoveRoute.IrasFollowUp], second.FollowUps);

        submission.Record.Status = EInvoiceStatus.Accepted;
        _fake.On("GET /document_submissions/sub-1/evidence/clearing", (HttpStatusCode.NotFound, null), (HttpStatusCode.OK, Evidence()));
        var pending = await Route(data).FollowUpAsync(submission, StorecoveRoute.IrasFollowUp, CancellationToken.None);
        Assert.Equal(("Processing", TimeSpan.FromHours(1)), (submission.Record.Ids.IrasStatus, pending.CheckAgainAfter));
        var answered = await Route(data).FollowUpAsync(submission, StorecoveRoute.IrasFollowUp, CancellationToken.None);
        Assert.Equal(("Successful", StorecoveMessages.IrasReceived, (TimeSpan?)null), (submission.Record.Ids.IrasStatus, answered.HistoryText, answered.CheckAgainAfter));
    }

    [Fact]
    public async Task TheWebhookQueue_BringsInSuppliersInvoices_AndAFailedDeliveryRejectsTheInvoice()
    {
        var data = Cafe();
        var submission = Submission("sub-9");
        _fake.On("GET /webhook_instances/",
            (HttpStatusCode.OK, """{"guid":"w1","body":"{\"document_guid\":\"rd-1\",\"legal_entity_id\":318224}"}"""),
            (HttpStatusCode.OK, """{"guid":"w2","body":"{\"guid\":\"sub-9\",\"event\":\"failed\",\"details\":\"Receiver not found on the Peppol network\"}"}"""),
            (HttpStatusCode.NoContent, null));
        _fake.On("GET /received_documents/rd-1/original", (HttpStatusCode.OK, "<Invoice/>"));

        Assert.True(await Route(data).RunChoresAsync(CancellationToken.None));

        var incoming = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal((EInvoiceCountry.Singapore, "rd-1", IncomingEInvoiceSource.TaxSystem), (incoming.Country, incoming.SystemId, incoming.Source));
        Assert.Contains(_fake.Calls, c => c.Key == "DELETE /webhook_instances/w1");
        Assert.Contains(_fake.Calls, c => c.Key == "DELETE /webhook_instances/w2");

        var result = await Route(data).PollAsync(submission, CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal("Receiver not found on the Peppol network", Assert.Single(result.Problems).SystemText);
        Assert.Empty(data.Settings.EInvoicing!.Singapore!.AccessPointEvents);
    }

    [Fact]
    public async Task IrasData_GoesForTheTillDayTheBusinessSaleAndTheClaimedPurchase_AndNothingElse()
    {
        var data = Cafe();
        Sale(data, "SG:gst", 109m, new DateTime(2026, 12, 1));
        Sale(data, "SG:gst", 218m, new DateTime(2026, 12, 1));
        Sale(data, "SG:gst", 1000m, new DateTime(2026, 12, 2), customerId: "CUS-1", includesTax: false);
        Sale(data, "SG:exempt-financial", 41.20m, new DateTime(2026, 12, 2), includesTax: false);
        Purchase(data, "SG:gst", 1000m, new DateTime(2026, 12, 3));
        Purchase(data, "SG:motor-car-gst", 1420m, new DateTime(2026, 12, 3));
        Purchase(data, "SG:none", 1180m, new DateTime(2026, 12, 4));
        Sale(data, "SG:gst", 545m, new DateTime(2026, 12, 10));

        Assert.True(await Route(data).RunChoresAsync(CancellationToken.None));

        var sent = data.IrasData!.ToDictionary(s => s.Id);
        Assert.Equal(["IRAS-DAY-20261201", "IRAS-EXP-EXP-1", "IRAS-REV-REV-3"], sent.Keys.Order(StringComparer.Ordinal));
        Assert.All(sent.Values, s => Assert.Equal((IrasDataStatus.Received, "sub-1"), (s.Status, s.AccessPointId)));
        Assert.Equal((2, "NA", "SR", 300m, 27m), (sent["IRAS-DAY-20261201"].RecordIds.Count, sent["IRAS-DAY-20261201"].Party,
            sent["IRAS-DAY-20261201"].GstCode, sent["IRAS-DAY-20261201"].Amount, sent["IRAS-DAY-20261201"].Gst));
        Assert.Equal((IrasDataKind.PurchaseOffNetwork, "TX", 1000m, 90m), (sent["IRAS-EXP-EXP-1"].Kind, sent["IRAS-EXP-EXP-1"].GstCode,
            sent["IRAS-EXP-EXP-1"].Amount, sent["IRAS-EXP-EXP-1"].Gst));

        var bodies = _fake.Bodies("POST /document_submissions");
        var day = bodies.Single(b => (string?)b["document"]!["invoice"]!["invoiceNumber"] == "SALES-20261201");
        Assert.Equal(("b2c_point_of_sale", true, "standard", 9m, 327m), ((string?)day["document"]!["invoice"]!["x2y"], (bool?)day["routing"]!["clearWithoutSending"],
            (string?)day["document"]!["invoice"]!["taxSubtotals"]![0]!["category"], (decimal?)day["document"]!["invoice"]!["taxSubtotals"]![0]!["percentage"],
            (decimal?)day["document"]!["invoice"]!["amountIncludingVat"]));
        var business = bodies.Single(b => (string?)b["document"]!["invoice"]!["x2y"] == "b2b");
        Assert.Equal(("Tiong Bahru Design Studio Pte. Ltd.", "SGUEN201933614M"),
            ((string?)business["document"]!["invoice"]!["accountingCustomerParty"]!["party"]!["companyName"],
                (string?)business["document"]!["invoice"]!["accountingCustomerParty"]!["publicIdentifiers"]![0]!["id"]));
        var purchase = bodies.Single(b => b["document"]!["invoice"]!["selfBillingMode"] != null);
        Assert.Equal((90m, "standard"), ((decimal?)purchase["document"]!["invoice"]!["taxSubtotals"]![0]!["taxAmount"],
            (string?)purchase["document"]!["invoice"]!["taxSubtotals"]![0]!["category"]));
    }

    [Fact]
    public async Task IrasData_FollowsIrasAnswer_AndAChangedSaleGoesAgainUnderItsUuid()
    {
        var data = Cafe(authorisedOn: null);
        Sale(data, "SG:gst", 109m, new DateTime(2026, 12, 1));
        await Route(data).RunChoresAsync(CancellationToken.None);
        var uuid = Assert.Single(data.IrasData!).Uuid;

        _fake.On("GET /document_submissions/sub-1/evidence/clearing", Evidence());
        _clock.Advance(TimeSpan.FromMinutes(16));
        await Route(data).RunChoresAsync(CancellationToken.None);
        Assert.Equal(IrasDataStatus.Successful, Assert.Single(data.IrasData!).Status);
        Assert.NotNull(data.Settings.EInvoicing!.Singapore!.CorppassAuthorisedOn);

        data.Revenues.Clear();
        Sale(data, "SG:gst", 218m, new DateTime(2026, 12, 1));
        _fake.On("POST /document_submissions", (HttpStatusCode.OK, """{"guid":"sub-2"}"""));
        _clock.Advance(TimeSpan.FromMinutes(16));
        await Route(data).RunChoresAsync(CancellationToken.None);

        var again = Assert.Single(data.IrasData!);
        Assert.Equal((uuid, "sub-2", 200m, 18m, IrasDataStatus.Received), (again.Uuid, again.AccessPointId, again.Amount, again.Gst, again.Status));
        var bodies = _fake.Bodies("POST /document_submissions");
        Assert.Equal(2, bodies.Count);
        Assert.Equal(uuid, (string?)bodies[1]["document"]!["invoice"]!["documentUuid"]);
        Assert.NotEqual((string?)bodies[0]["idempotencyGuid"], (string?)bodies[1]["idempotencyGuid"]);
    }

    [Fact]
    public async Task RejectingASuppliersInvoice_SendsAnInvoiceResponse()
    {
        var item = new IncomingEInvoice { Country = EInvoiceCountry.Singapore, SystemId = "rd-1", Number = "KS-2211" };

        var result = await Route(Cafe()).RejectIncomingAsync(item, "Charged for 40 kg, 30 kg delivered", CancellationToken.None);

        Assert.Equal((true, StorecoveMessages.RejectSent), Outcome(result));
        var body = _fake.Body("POST /document_submissions");
        Assert.Equal(("rd-1", "invoice_response", "RE", "Charged for 40 kg, 30 kg delivered"), ((string?)body["forDocumentGuid"],
            (string?)body["document"]!["documentType"], (string?)body["document"]!["invoiceResponse"]!["responseCode"],
            (string?)body["document"]!["invoiceResponse"]!["clarifications"]![0]!["clarification"]));
    }

    #region The café

    private StorecoveRoute Route(CompanyData data) => new(EInvoiceRouteContext.For(data, EInvoiceCountry.Singapore, new HttpClient(_fake), _clock), Rules);

    private static (bool, string) Outcome(EInvoiceConnectionResult result) => (result.Ok, result.Summary);

    private static CompanyData Cafe(string? entityId = EntityId, bool peppolIdActive = true, DateTime? authorisedOn = null)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Moh Guan Coffee Pte. Ltd.";
        company.Address = "1 Seng Poh Road";
        company.City = "Singapore";
        company.PostalCode = "168890";
        company.Country = "Singapore";
        company.EInvoicing = new CompanyEInvoiceIdentity { LegalRegistrationId = Uen };
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-SG", Country = "SG", AgencyId = "sg-iras", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular",
                Number = Uen
            }
        ];
        data.Settings.Localization.Currency = "SGD";
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Singapore = new SingaporeEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2026, 7, 1), RequirementFrom = new DateTime(2026, 7, 1), LegalEntityId = entityId,
                PeppolIdActive = peppolIdActive, SendToIras = true, CorppassAuthorisedOn = authorisedOn, FetchIncoming = true,
                CorppassAdminName = "Tan Mei Ling", CorppassAdminEmail = "meiling@mohguan.sg"
            },
            Credentials = new EInvoiceCredentials { AccessPointApiKey = Key }
        };
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Tiong Bahru Design Studio", CompanyName = "Tiong Bahru Design Studio Pte. Ltd.",
            EInvoicing = new CustomerEInvoiceDetails { LegalId = "201933614M" }
        });
        return data;
    }

    private static EInvoiceSubmission Submission(string? accessPointId = null)
    {
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Singapore, Format = EInvoiceFormat.UblPeppol, Status = EInvoiceStatus.Sending, SentAt = new DateTime(2026, 12, 10, 11, 59, 30),
            Ids = new EInvoiceIdentifiers { Uuid = "7d5f8d9e-0000-4000-8000-000000000035", AccessPointId = accessPointId }
        };
        var document = new EInvoiceDocument { Number = "INV-2026-0035" };
        document.Buyer.ElectronicAddress = new EInvoiceId("SGUEN201933614M", SingaporeIds.PeppolScheme);
        var file = new EInvoiceFile { Content = Encoding.UTF8.GetBytes("<Invoice>INV-2026-0035</Invoice>"), FileName = "INV-2026-0035.xml", Format = EInvoiceFormat.UblPeppol };
        return new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = "INV-35", Record = record, Document = document, File = file };
    }

    private static void Sale(CompanyData data, string codeId, decimal amount, DateTime date, string? customerId = null, bool includesTax = true)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, includesTax);
        var tax = TaxPartMath.Tax(parts);
        var total = includesTax ? amount : amount + tax;
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, CustomerId = customerId, OriginalCurrency = "SGD", Quantity = 1, UnitPrice = total - tax,
            Amount = total - tax, Subtotal = total - tax, Total = total, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts,
            PaymentStatus = RevenuePaymentStatus.Paid, CreatedAt = date.AddHours(20)
        };
        UsdConversion.SetAmounts(sale, 0.74m);
        data.Revenues.Add(sale);
    }

    private static void Purchase(CompanyData data, string codeId, decimal amount, DateTime date)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var purchase = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, OriginalCurrency = "SGD", Quantity = 1, UnitPrice = amount, Amount = amount,
            Total = amount + tax, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts, ReferenceNumber = "B-" + (data.Expenses.Count + 1),
            LineItems = [new LineItem { Description = "Bill", Quantity = 1, UnitPrice = amount, TaxCodeId = codeId }], CreatedAt = date.AddHours(10)
        };
        UsdConversion.SetAmounts(purchase, 0.74m);
        data.Expenses.Add(purchase);
    }

    private static string Entity(string corppass) => $$$"""
        {"id":318224,"party_name":"Moh Guan Coffee Pte. Ltd.","country":"SG","peppol_identifiers":[
          {"identifier":"SGUEN202415877K","scheme":"SG:UEN","superscheme":"iso6523-actorid-upis","corppass":{"status":"{{{corppass}}}"}}]}
        """;

    private static string Evidence() => """
        {"guid":"sub-1","sender":"202415877K","receiver":"201933614M","network":"peppol","documents":[],
         "evidence":{"transmission_id":"t-1","message_id":"m-1","acknowledgement_id":"ack-1","correlation_id":"c-1","document_id":"7d5f8d9e-0000-4000-8000-000000000035"}}
        """;

    #endregion

    /// <summary>One call the fake Storecove received.</summary>
    private sealed record Call(string Key, string Path, string? Authorization, string Body);

    /// <summary>Stands in for Storecove's API; each path answers in turn, repeating the last, and the webhook queue starts empty.</summary>
    private sealed class FakeStorecove : HttpMessageHandler
    {
        private readonly Dictionary<string, Queue<(HttpStatusCode Status, string? Body)>> _answers = [];
        public List<Call> Calls { get; } = [];
        public bool Down { get; set; }

        public FakeStorecove()
        {
            On($"GET /legal_entities/{EntityId}", Entity("corppass_succeeded"));
            On("POST /document_submissions", (HttpStatusCode.OK, """{"guid":"sub-1"}"""));
            On("GET /webhook_instances/", (HttpStatusCode.NoContent, null));
        }

        public void On(string key, string body) => On(key, (HttpStatusCode.OK, body));

        public void On(string key, params (HttpStatusCode, string?)[] answers) => _answers[key] = new Queue<(HttpStatusCode, string?)>(answers);

        public JsonNode Body(string key) => JsonNode.Parse(Calls.Last(c => c.Key == key).Body)!;

        public List<JsonNode> Bodies(string key) => Calls.Where(c => c.Key == key).Select(c => JsonNode.Parse(c.Body)!).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
                throw new HttpRequestException("No route to host");
            var path = request.RequestUri!.AbsolutePath["/api/v2".Length..];
            var key = $"{request.Method} {path}";
            var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add(new Call(key, path, request.Headers.Authorization?.ToString(), body));
            if (!_answers.TryGetValue(key, out var queue) || queue.Count == 0)
                return new HttpResponseMessage(request.Method == HttpMethod.Delete ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
            var (status, text) = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
            return new HttpResponseMessage(status) { Content = text == null ? null : new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }
}
