using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.ComplTestKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>A payment complement taken through the outbox and Facturapi's documented answers: stamped, refused, an outage, a slow SAT and a repeated key.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ComplRouteTests : IDisposable
{
    private const string Post = "POST /v2/invoices";
    private const string Get = "GET /v2/invoices/" + ComplementId;
    private const string Xml = "GET /v2/invoices/" + ComplementId + "/xml";
    private const string Search = "GET /v2/invoices";

    private readonly EInvoicingScope _scope = new();
    private readonly ComplFakeFacturapi _fake = new();

    public void Dispose() => _scope.Dispose();

    private EInvoiceOutboxService Outbox() => new(_scope.Clock, new HttpClient(_fake));

    private static (CompanyData Data, Invoice Invoice, Payment Payment) Issued()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1", reference: "SPEI 7781203");
        MexicoComplements.Issue(data, payment);
        return (data, invoice, payment);
    }

    [Fact]
    public async Task AStampedComplement_KeepsItsIdsAndXml_AndShowsInTheInvoicesHistory()
    {
        var (data, invoice, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.OK, Cfdi("valid")));
        _fake.On(Xml, (HttpStatusCode.OK, StampedComplementXml));

        var pass = await Outbox().RunAsync(data);

        var record = payment.EInvoice!;
        Assert.Equal((1, 1, EInvoiceStatus.Accepted), (pass.Sent, pass.Accepted, record.Status));
        Assert.Equal((ComplementId, ComplementUuid, "30001000000500003456"), (record.Ids.FacturapiId, record.Ids.Uuid, record.Ids.SatCertificateNumber));
        Assert.StartsWith("https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id=" + ComplementUuid, record.Ids.QrUrl);
        var receipt = Assert.Single(record.Receipts);
        Assert.Equal((CfdiComplement.ReceiptKind, StampedComplementXml), (receipt.Kind, Encoding.UTF8.GetString(receipt.Content)));
        Assert.Equal(FacturapiMessages.PaymentComplementStamped, record.History[^1].Text);
        Assert.Null(record.Deadline);
        Assert.Equal(FacturapiMessages.PaymentComplementStamped, invoice.EInvoice!.History[^1].Text);
        Assert.Empty(data.EInvoiceOutbox!);
        Assert.Equal(Encoding.UTF8.GetString(record.File!), Assert.Single(_fake.To(Post)).Body);
    }

    [Fact]
    public async Task AValidationError_IsRefusedWithFacturapisOwnWords()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.BadRequest, """
            {"message":"No se encontró el RFC [XIA190128J61] en la Lista de Contribuyentes Obligados.","status":400,"code":"invoice_stamping_validation_error",
             "errors":[{"message":"No se encontró el RFC [XIA190128J61] en la Lista de Contribuyentes Obligados.","code":"402","source":"pac"}],"ok":false}
            """));

        var pass = await Outbox().RunAsync(data);

        var record = payment.EInvoice!;
        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("402", EInvoiceProblemSource.TaxSystem, MexicoComplements.RefusedMeaning), (problem.Code, problem.Source, problem.Meaning));
        Assert.Contains("Lista de Contribuyentes Obligados", problem.SystemText);
        var rejection = Assert.Single(pass.Rejections);
        Assert.Equal((EInvoiceDocumentKind.PaymentComplement, "PAY-1", "A-0042"), (rejection.Kind, rejection.DocumentId, rejection.Number));
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task AReceiverTheSatDoesntKnow_PointsAtTheCustomer()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.BadRequest, """
            {"ok":false,"message":"El régimen fiscal no está permitido para el RFC en los registros del SAT.","status":400,"code":"tax_system_not_allowed_for_tax_id"}
            """));

        await Outbox().RunAsync(data);

        var problem = Assert.Single(payment.EInvoice!.Problems);
        Assert.Equal(("tax_system_not_allowed_for_tax_id", EInvoiceFieldTarget.Customer), (problem.Code, problem.Field!.Target));
    }

    [Fact]
    public async Task AnOutage_IsTriedAgainLater_AndNothingIsRefused()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.ServiceUnavailable, """{"ok":false,"message":"Service unavailable","status":503,"code":"internal_error"}"""));

        var pass = await Outbox().RunAsync(data);

        Assert.Equal((1, EInvoiceStatus.WaitingToSend), (pass.TriedAgainLater, payment.EInvoice!.Status));
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceOutboxAction.Send, 1), (item.Action, item.Attempts));

        _fake.Fail(Post);
        _scope.Clock.Advance(TimeSpan.FromMinutes(2));
        pass = await Outbox().RunAsync(data);
        Assert.Equal((1, EInvoiceStatus.WaitingToSend, 2), (pass.TriedAgainLater, payment.EInvoice.Status, item.Attempts));
        Assert.Empty(payment.EInvoice.Problems);
    }

    [Fact]
    public async Task ASlowSat_IsFollowedUpByItsId_AndNeverPostedAgain()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.Accepted, Cfdi("pending", uuid: null)));
        _fake.On(Get, (HttpStatusCode.OK, Cfdi("valid")));
        _fake.On(Xml, (HttpStatusCode.OK, StampedComplementXml));

        await Outbox().RunAsync(data);

        var record = payment.EInvoice!;
        Assert.Equal((EInvoiceStatus.Sending, ComplementId), (record.Status, record.Ids.FacturapiId));
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal(EInvoiceOutboxAction.Poll, item.Action);
        Assert.Equal(_scope.Clock.Now.UtcDateTime.AddMinutes(10), item.NextAttemptAt);

        _scope.Clock.Advance(TimeSpan.FromMinutes(10));
        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Single(_fake.To(Post));
        Assert.Single(_fake.To(Get));
    }

    [Fact]
    public async Task AKeyFacturapiHasSeen_IsLookedUpByItsExternalId_NotStampedTwice()
    {
        var (data, _, payment) = Issued();
        var key = CfdiComplement.KeyOf(payment.EInvoice!.File)!;
        _fake.On(Post, (HttpStatusCode.Conflict, """
            {"ok":false,"message":"La clave de idempotencia (idempotency_key) ya está siendo usada.","status":409,"code":"idempotency_key_in_use"}
            """));
        _fake.On(Search, (HttpStatusCode.OK, $$"""{"page":1,"total_pages":1,"total_results":1,"data":[{{Cfdi("valid")}}]}"""));
        _fake.On(Xml, (HttpStatusCode.OK, StampedComplementXml));

        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, ComplementUuid), (payment.EInvoice.Status, payment.EInvoice.Ids.Uuid));
        Assert.Contains("external_id=" + key, Assert.Single(_fake.To(Search)).PathAndQuery);
        Assert.Contains("type=P", _fake.To(Search).Single().PathAndQuery);
        Assert.Single(_fake.To(Post));
    }

    [Fact]
    public async Task AComplementFacturapiAlreadyHolds_IsAskedAbout_NeverPostedAgain()
    {
        var (data, _, payment) = Issued();
        payment.EInvoice!.Ids.FacturapiId = ComplementId;
        _fake.On(Get, (HttpStatusCode.OK, Cfdi("valid")));
        _fake.On(Xml, (HttpStatusCode.ServiceUnavailable, "{}"), (HttpStatusCode.OK, StampedComplementXml));

        await Outbox().RunAsync(data);
        Assert.Equal(EInvoiceStatus.Sending, payment.EInvoice.Status);

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, payment.EInvoice.Status);
        Assert.Empty(_fake.To(Post));
        Assert.Equal(2, _fake.To(Get).Count());
    }

    [Fact]
    public async Task AComplementThatFailsAfterASlowSat_IsRefused()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.Accepted, Cfdi("pending", uuid: null)));
        _fake.On(Get, (HttpStatusCode.OK, Cfdi("failed", uuid: null)));

        await Outbox().RunAsync(data);
        _scope.Clock.Advance(TimeSpan.FromMinutes(10));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Rejected, MexicoComplements.FailedMeaning), (payment.EInvoice!.Status, Assert.Single(payment.EInvoice.Problems).Meaning));
    }

    [Fact]
    public async Task NoFacturapiKey_StopsTheComplementBeforeAnythingIsSent()
    {
        var (data, _, payment) = Issued();
        data.Settings.EInvoicing!.Credentials.FacturapiKey = null;

        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Rejected, "ARGO-MX-KEY"), (payment.EInvoice!.Status, Assert.Single(payment.EInvoice.Problems).Code));
        Assert.Empty(_fake.Calls);
    }

    [Fact]
    public async Task ARefusedComplement_GoesAgainWhenThePaymentIsSaved()
    {
        var (data, _, payment) = Issued();
        _fake.On(Post, (HttpStatusCode.BadRequest, """{"ok":false,"message":"El campo numOperacion no es válido.","status":400,"code":"invalid_request"}"""),
            (HttpStatusCode.OK, Cfdi("valid")));
        _fake.On(Xml, (HttpStatusCode.OK, StampedComplementXml));
        await Outbox().RunAsync(data);
        Assert.Equal(EInvoiceStatus.Rejected, payment.EInvoice!.Status);

        MexicoComplements.Issue(data, payment);
        await Outbox().RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, payment.EInvoice!.Status);
        Assert.Equal(2, _fake.To(Post).Count());
        Assert.Contains(payment.EInvoice.History, h => h.Text == EInvoiceResults.SentAgain);
    }
}
