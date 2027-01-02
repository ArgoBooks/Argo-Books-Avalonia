using System.Net;
using System.Text;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoStampKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

// The answers follow Facturapi's API reference: the organization, invoice and error objects, the 202 answer while the SAT is slow, and idempotency.
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class MexicoStampRouteTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public MexicoStampRouteTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);
        _scope.Clock.Now = Now;
    }

    public void Dispose() => _scope.Dispose();

    private const string Xml = "GET /invoices/" + FacturapiId + "/xml";
    private const string Email = "POST /invoices/" + FacturapiId + "/email";
    private const string ById = "GET /invoices/" + FacturapiId;

    [Fact]
    public async Task TestConnection_WithTheTestKey_ConnectsInTestMode()
    {
        var fake = new FakeFacturapi().On("GET /organizations/me", Organization(ready: false, pendingSteps: ["certificate", "manifiesto"]));
        var data = Company(live: false);
        data.Settings.EInvoicing!.Mexico!.OrganizationName = null;

        var result = await Route(data, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((true, EInvoiceEnvironment.Test, FacturapiMessages.ConnectedTest), (result.Ok, result.Environment, result.Summary));
        var mexico = data.Settings.EInvoicing.Mexico;
        Assert.Equal("Nopal Digital", mexico.OrganizationName);
        Assert.Equal(new List<string> { "certificate", "manifiesto" }, mexico.PendingSteps);
        Assert.Equal("Bearer " + TestKey, fake.Requests.Single().Authorization);
        Assert.Equal("www.facturapi.io", fake.Requests.Single().Uri.Host);
    }

    [Fact]
    public async Task TestConnection_WithTheLiveKey_ConnectsLiveOnlyWhenTheOrganizationIsReady()
    {
        var ready = await Route(Company(), new FakeFacturapi().On("GET /organizations/me", Organization()), _scope.Clock).TestConnectionAsync(CancellationToken.None);
        Assert.Equal((true, EInvoiceEnvironment.Production, FacturapiMessages.ConnectedLive), (ready.Ok, ready.Environment, ready.Summary));

        var data = Company();
        var notReady = await Route(data, new FakeFacturapi().On("GET /organizations/me", Organization(ready: false, pendingSteps: ["legal", "custom_step"])), _scope.Clock)
            .TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, FacturapiMessages.LiveNotReady), (notReady.Ok, notReady.Summary));
        Assert.Equal(new List<string> { "legal", "Paso pendiente: custom_step" }, data.Settings.EInvoicing!.Mexico!.PendingSteps);
    }

    [Fact]
    public async Task TestConnection_RefusesTheUserKeyWithoutCallingFacturapi()
    {
        var data = Company();
        data.Settings.EInvoicing!.Credentials.FacturapiKey = "sk_user_account_0001";
        var fake = new FakeFacturapi();

        var result = await Route(data, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None);

        Assert.Equal((false, FacturapiMessages.UserKey), (result.Ok, result.Summary));
        Assert.Empty(fake.Requests);

        data.Settings.EInvoicing.Credentials.FacturapiKey = null;
        Assert.Equal(FacturapiMessages.NoKey, (await Route(data, fake, _scope.Clock).TestConnectionAsync(CancellationToken.None)).Summary);
    }

    [Fact]
    public async Task TestConnection_SaysWhenTheKeyIsRefusedFacturapiIsDownOrTheRfcDiffers()
    {
        var refused = new FakeFacturapi().On("GET /organizations/me", Error(401, "api_key_invalid", "Invalid API key"), HttpStatusCode.Unauthorized);
        Assert.Equal(FacturapiMessages.KeyRefused, (await Route(Company(), refused, _scope.Clock).TestConnectionAsync(CancellationToken.None)).Summary);

        var down = new FakeFacturapi().On("GET /organizations/me", "{}", HttpStatusCode.ServiceUnavailable);
        Assert.Equal(FacturapiMessages.Unavailable, (await Route(Company(), down, _scope.Clock).TestConnectionAsync(CancellationToken.None)).Summary);

        var data = Company();
        data.Settings.EInvoicing!.Mexico!.OrganizationName = "Nopal Digital";
        var other = new FakeFacturapi().On("GET /organizations/me", Organization(rfc: "OTR200101AB1"));
        var result = await Route(data, other, _scope.Clock).TestConnectionAsync(CancellationToken.None);
        Assert.Equal((false, FacturapiMessages.OtherRfc), (result.Ok, result.Summary));
        Assert.Empty(data.Settings.EInvoicing.Mexico.PendingSteps);
    }

    [Fact]
    public async Task Stamp_PostsTheStoredFileAndKeepsTheUuidSealsXmlAndEmail()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List())
            .On("POST /invoices", Stamp())
            .On(Xml, StampedXml)
            .On(Email, "{\"ok\":true}");

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.False(result.TryAgain);
        Assert.Equal((FacturapiId, Uuid, SatCertificate, VerificationUrl), (result.Ids!.FacturapiId, result.Ids.Uuid, result.Ids.SatCertificateNumber, result.Ids.QrUrl));
        Assert.Equal(submission.File.Content, fake.To("POST /invoices").Single().Body);
        Assert.Equal("Bearer " + LiveKey, fake.To("POST /invoices").Single().Authorization);
        Assert.Contains("external_id=A-0041", fake.To("GET /invoices").Single().Uri.Query);

        var receipt = Assert.Single(result.Receipts);
        Assert.Equal(FacturapiRoute.CfdiReceipt, receipt.Kind);
        Assert.Equal($"{CompanyRfc}_A-0041_{Uuid}.xml", receipt.FileName);
        Assert.Equal(StampedXml, Encoding.UTF8.GetString(receipt.Content));

        Assert.Single(fake.To(Email));
        Assert.Empty(fake.To(Email).Single().Body);
        Assert.Equal(FacturapiMessages.EmailedToCustomer, result.HistoryText);
        Assert.Contains(submission.Record.History, h => h.Text == FacturapiMessages.Stamped);
        Assert.Equal(FacturapiId, submission.Record.Ids.FacturapiId);
    }

    [Fact]
    public async Task Stamp_InTestMode_NeverEmailsTheCustomer()
    {
        var data = Company(live: false);
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi().On("GET /invoices", List()).On("POST /invoices", Stamp()).On(Xml, StampedXml);

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Empty(fake.To(Email));
        Assert.Equal(FacturapiMessages.StampedTest, result.HistoryText);
    }

    [Fact]
    public async Task Stamp_WhenTheEmailFails_StillAcceptsAndSaysSo()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi().On("GET /invoices", List()).On("POST /invoices", Stamp()).On(Xml, StampedXml).Fail(Email);

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, FacturapiMessages.EmailFailed), (result.Status, result.HistoryText));
    }

    [Fact]
    public async Task Stamp_AValidationError_IsRejectedWithFacturapisWordsAndTheField()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List())
            .On("POST /invoices", Error(400, "invalid_request", "La clave de producto no es válida", "items.1.product.product_key",
                ("invalid_product_key", "items.1.product.product_key", "La clave de producto 81112501X no existe en el catálogo del SAT")), HttpStatusCode.BadRequest);

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(EInvoiceProblemSource.TaxSystem, problem.Source);
        Assert.Equal("invalid_product_key", problem.Code);
        Assert.Equal("La clave de producto 81112501X no existe en el catálogo del SAT", problem.SystemText);
        Assert.Equal(FacturapiMessages.Refused, problem.Meaning);
        Assert.Equal((EInvoiceFieldTarget.Product, "SatProductKey", 1), (problem.Field!.Target, problem.Field.Name, problem.Field.LineIndex));
    }

    [Fact]
    public async Task Stamp_TheSatsRegisterRefusals_SayWhatToFixOnTheCustomer()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List())
            .On("POST /invoices", Error(400, "legal_name_mismatch", "El nombre del receptor no coincide con el registrado en el SAT", "customer.legal_name"),
                HttpStatusCode.BadRequest);

        var problem = Assert.Single((await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None)).Problems);

        Assert.Equal((FacturapiMessages.NameMismatch, FacturapiMessages.NameMismatchStep), (problem.Meaning, problem.WhatToDo.Single()));
        Assert.Equal((EInvoiceFieldTarget.Customer, "Name"), (problem.Field!.Target, problem.Field.Name));
    }

    [Theory]
    [InlineData("customer.tax_id", EInvoiceFieldTarget.Customer, "TaxNumber", null)]
    [InlineData("customer.tax_system", EInvoiceFieldTarget.Customer, "MexicoRegimenFiscal", null)]
    [InlineData("customer.address.zip", EInvoiceFieldTarget.Customer, "MexicoPostalCode", null)]
    [InlineData("payment_form", EInvoiceFieldTarget.Invoice, "MexicoFormaPago", null)]
    [InlineData("use", EInvoiceFieldTarget.Invoice, "MexicoUsoCfdi", null)]
    [InlineData("items.0.quantity", EInvoiceFieldTarget.Line, "Quantity", 0)]
    [InlineData("items.2.product.description", EInvoiceFieldTarget.Line, "Description", 2)]
    public void FieldOf_MapsFacturapisPathToTheArgoField(string path, EInvoiceFieldTarget target, string name, int? line)
    {
        var field = FacturapiRoute.FieldOf("invalid_request", path)!;
        Assert.Equal((target, name, line), (field.Target, field.Name, field.LineIndex));
    }

    [Fact]
    public async Task Stamp_AnOutage_TriesAgainLater()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var down = new FakeFacturapi().On("GET /invoices", List())
            .On("POST /invoices", Error(503, "invoice_stamping_service_unavailable", "El servicio de timbrado no está disponible"), HttpStatusCode.ServiceUnavailable);

        var result = await Route(data, down, _scope.Clock).SendAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.WaitingToSend, true, FacturapiMessages.Unreachable), (result.Status, result.TryAgain, result.HistoryText));

        var limited = new FakeFacturapi().On("GET /invoices", List()).On("POST /invoices", Error(429, "rate_limit_exceeded", "Too many requests"), HttpStatusCode.TooManyRequests);
        Assert.True((await Route(data, limited, _scope.Clock).SendAsync(submission, CancellationToken.None)).TryAgain);

        var unreachable = new FakeFacturapi().Fail("GET /invoices");
        var offline = await Route(data, unreachable, _scope.Clock).SendAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.WaitingToSend, true), (offline.Status, offline.TryAgain));
        Assert.Empty(unreachable.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_WhileTheSatIsSlow_WaitsForTheSameCfdiWithoutPostingAgain()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List())
            .On("POST /invoices", Stamp(status: "pending"), HttpStatusCode.Accepted)
            .On(ById, Stamp(status: "pending")).On(ById, Stamp())
            .On(Xml, StampedXml).On(Email, "{\"ok\":true}");
        var route = Route(data, fake, _scope.Clock);

        var pending = await route.SendAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromMinutes(10), FacturapiMessages.StampPending), (pending.Status, pending.CheckAgainAfter, pending.HistoryText));
        Assert.Equal(FacturapiId, submission.Record.Ids.FacturapiId);

        var still = await route.PollAsync(submission, CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Sending, still.Status);

        var done = await route.PollAsync(submission, CancellationToken.None);
        Assert.Equal((EInvoiceStatus.Accepted, Uuid), (done.Status, done.Ids!.Uuid));
        Assert.Single(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_AfterAnAnswerWasLost_FindsTheCfdiByArgosIdInsteadOfStampingAgain()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List(Stamp(number: "A-0040", id: "otro"), Stamp()))
            .On(Xml, StampedXml).On(Email, "{\"ok\":true}");

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Accepted, FacturapiId), (result.Status, result.Ids!.FacturapiId));
        Assert.Empty(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_AfterTheXmlDidNotDownload_FinishesWithoutStampingAgain()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List())
            .On("POST /invoices", Stamp())
            .On(Xml, "{}", HttpStatusCode.BadGateway).On(Xml, StampedXml)
            .On(ById, Stamp())
            .On(Email, "{\"ok\":true}");
        var route = Route(data, fake, _scope.Clock);

        var first = await route.SendAsync(submission, CancellationToken.None);
        Assert.Equal((true, FacturapiMessages.FetchingXml), (first.TryAgain, first.HistoryText));
        Assert.Equal(FacturapiId, submission.Record.Ids.FacturapiId);

        var second = await route.SendAsync(submission, CancellationToken.None);
        Assert.Equal(EInvoiceStatus.Accepted, second.Status);
        Assert.Single(second.Receipts);
        Assert.Single(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_AFailedCfdiFromBeforeThisFile_DoesNotStopANewStamp()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi()
            .On("GET /invoices", List(Stamp(status: "failed", id: "fallido", createdAt: "2027-03-09T10:00:00.000Z")))
            .On("POST /invoices", Stamp()).On(Xml, StampedXml).On(Email, "{\"ok\":true}");

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Accepted, result.Status);
        Assert.Single(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_ThatFacturapiGaveUpOn_IsRejectedSoItCanBeSentAgain()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        submission.Record.Ids.FacturapiId = FacturapiId;
        var fake = new FakeFacturapi()
            .On(ById, Stamp(status: "failed"))
            .On("GET /invoices", List(Stamp(status: "failed")));

        var result = await Route(data, fake, _scope.Clock).PollAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal(FacturapiMessages.StampFailed, result.Problems.Single().Meaning);
        Assert.Empty(fake.To("POST /invoices"));
    }

    [Fact]
    public async Task Stamp_WhileTheSameRequestIsInProgress_ChecksAgainSoon()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi().On("GET /invoices", List())
            .On("POST /invoices", Error(409, "idempotency_key_in_use", "A request with this idempotency key is in progress"), HttpStatusCode.Conflict);

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal((EInvoiceStatus.Sending, TimeSpan.FromMinutes(1)), (result.Status, result.CheckAgainAfter));
    }

    [Fact]
    public async Task Stamp_WithTheWrongKind_OfKeyIsStoppedBeforeCallingFacturapi()
    {
        var data = Company(live: false);
        var submission = Submission(data, PaidInOne(data), EInvoiceEnvironment.Production);
        var fake = new FakeFacturapi();

        var result = await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None);

        Assert.Equal(EInvoiceStatus.Rejected, result.Status);
        Assert.Equal((MexicoChecks.KeyModeWrong, "FacturapiKey"), (result.Problems.Single().Meaning, result.Problems.Single().Field!.Name));
        Assert.Empty(fake.Requests);
    }

    [Fact]
    public async Task Stamp_AnUnacceptedKey_IsRejectedWithTheKeyField()
    {
        var data = Company();
        var submission = Submission(data, PaidInOne(data));
        var fake = new FakeFacturapi().On("GET /invoices", List())
            .On("POST /invoices", Error(401, "api_key_invalid", "Invalid API key"), HttpStatusCode.Unauthorized);

        var problem = Assert.Single((await Route(data, fake, _scope.Clock).SendAsync(submission, CancellationToken.None)).Problems);

        Assert.Equal(FacturapiMessages.KeyNotAccepted, problem.Meaning);
        Assert.Equal((EInvoiceFieldTarget.Settings, "FacturapiKey"), (problem.Field!.Target, problem.Field.Name));
    }

    [Fact]
    public void TheModule_StampsBeforeTheInvoicePrints()
    {
        var data = Company();
        Assert.True(new MexicoModule().NeedsAnswerBeforePrinting(data, Document(data, PaidInOne(data))));
    }
}
