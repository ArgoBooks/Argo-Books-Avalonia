using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.MexicoCancelKit;
using Says = ArgoBooks.Core.EInvoicing.Mexican.CfdiCancellationMessages;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>Cancelling a stamped CFDI with the SAT through the issuer, the outbox and Facturapi's documented answers: at once, after the customer's yes, refused, expired, replaced under motive 01, and through outages.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class MexicoCancelRouteTests : IDisposable
{
    private const string DeletePath = "DELETE /invoices/" + CancelFakeFacturapi.InvoiceId;
    private const string GetPath = "GET /invoices/" + CancelFakeFacturapi.InvoiceId;
    private const string AcusePath = "GET /invoices/" + CancelFakeFacturapi.InvoiceId + "/cancellation_receipt/xml";

    private readonly EInvoicingScope _scope = new();
    private readonly CancelFakeFacturapi _fake = new();

    public MexicoCancelRouteTests() => EInvoicingRelease.Set(EInvoiceCountry.Mexico, true);

    public void Dispose() => _scope.Dispose();

    private Task<EInvoiceOutboxPass> Run(CompanyData data) => new EInvoiceOutboxService(_scope.Clock, new HttpClient(_fake)).RunAsync(data);

    private DateTime Now => _scope.Clock.Now.UtcDateTime;

    private static (CompanyData Data, Invoice Invoice, CorrectionNote Note) Cancelled(CorrectionKind kind = CorrectionKind.CancelInFull, string? motive = null,
        string? key = TestKey)
    {
        var data = Company(key);
        var invoice = Stamped(data);
        var issued = Issue(data, invoice, kind, motive);
        Assert.False(issued.Issue.Stopped);
        return (data, invoice, data.CorrectionNotes!.Single(n => n.InvoiceId == invoice.Id));
    }

    private static List<string> History(EInvoiceRecord record) => record.History.Select(h => h.Text).ToList();

    [Fact]
    public async Task Motive02_TheSatCancelsAtOnce_AndTheAcuseIsKeptOnBothRecords()
    {
        var (data, invoice, note) = Cancelled();
        var record = note.EInvoice!;
        Assert.Equal((EInvoiceStatus.WaitingToSend, "02"), (record.Status, Request(record).Motive));

        var pass = await Run(data);

        var call = Assert.Single(_fake.To(DeletePath));
        Assert.Equal(("?motive=02", "Bearer " + TestKey), (call.Query, call.Authorization));
        Assert.Equal((1, 1), (pass.Sent, pass.Accepted));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal([FacturapiMessages.CancelRequested, FacturapiMessages.Cancelled], History(record).TakeLast(2));
        var acuse = Assert.Single(record.Receipts);
        Assert.Equal((CfdiCancellation.AcuseKind, note.Number + "-acuse.xml", CancelFakeFacturapi.Acuse), (acuse.Kind, acuse.FileName, Encoding.UTF8.GetString(acuse.Content)));
        Assert.Equal(CancelFakeFacturapi.InvoiceId, record.Ids.FacturapiId);
        Assert.True(CfdiCancellation.IsRequest(record));

        var original = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.Accepted, original.Status);
        Assert.Equal([FacturapiMessages.Stamped, FacturapiMessages.CancelRequested, FacturapiMessages.Cancelled], History(original));
        Assert.Equal(Now, CfdiCancellation.CancelledOn(original));
        Assert.Equal(CfdiCancellation.AcuseKind, Assert.Single(original.Receipts).Kind);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task Motive03_WaitsForTheCustomersYes_ThenTheSatCancels()
    {
        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("valid", "pending"));
        _fake.On(GetPath, CancelFakeFacturapi.Invoice("valid", "pending"), CancelFakeFacturapi.Invoice("valid", "pending"), CancelFakeFacturapi.Invoice("canceled", "accepted"));
        var (data, invoice, note) = Cancelled(motive: "03");
        var record = note.EInvoice!;

        await Run(data);

        Assert.Equal("?motive=03", Assert.Single(_fake.To(DeletePath)).Query);
        Assert.Equal((EInvoiceStatus.Sending, FacturapiMessages.WaitingForAcceptance), (record.Status, record.History.Last().Text));
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceOutboxAction.Poll, Now.AddHours(1)), (item.Action, item.NextAttemptAt));
        Assert.Null(CfdiCancellation.CancelledOn(invoice.EInvoice!));
        Assert.Empty(_fake.To(AcusePath));

        _scope.Clock.Advance(TimeSpan.FromMinutes(30));
        await Run(data);
        Assert.Empty(_fake.To(GetPath));

        _scope.Clock.Advance(TimeSpan.FromMinutes(30));
        await Run(data);
        var lines = record.History.Count;
        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await Run(data);
        Assert.Equal(lines, record.History.Count);
        Assert.Equal(EInvoiceStatus.Sending, record.Status);

        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await Run(data);

        Assert.Equal(3, _fake.To(GetPath).Count());
        Assert.Single(_fake.To(DeletePath));
        Assert.Equal((EInvoiceStatus.Accepted, FacturapiMessages.Cancelled), (record.Status, record.History.Last().Text));
        Assert.Single(record.Receipts);
        Assert.NotNull(CfdiCancellation.CancelledOn(invoice.EInvoice!));
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Theory]
    [InlineData("rejected", Says.CustomerRefused, Says.RefusedByCustomer)]
    [InlineData("expired", Says.Expired, Says.NotAnswered)]
    public async Task ACancellationTheCustomerTurnsDownOrLetsExpire_IsRejected_AndTheCfdiStands(string state, string meaning, string line)
    {
        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("valid", "pending"));
        _fake.On(GetPath, CancelFakeFacturapi.Invoice("valid", state));
        var (data, invoice, note) = Cancelled();
        var record = note.EInvoice!;
        await Run(data);

        _scope.Clock.Advance(TimeSpan.FromHours(1));
        var pass = await Run(data);

        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal((EInvoiceProblemSource.Customer, state, meaning), (problem.Source, problem.Code, problem.Meaning));
        Assert.Equal((line, EInvoiceHistoryState.Failed), (record.History.Last().Text, record.History.Last().State));
        Assert.Single(pass.Rejections);
        var original = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Accepted, line), (original.Status, original.History.Last().Text));
        Assert.Null(CfdiCancellation.CancelledOn(original));
        Assert.Empty(_fake.To(AcusePath));
    }

    [Fact]
    public async Task ARefusedCancellation_SentAgain_AsksFacturapiAgain()
    {
        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("valid", "pending"), CancelFakeFacturapi.Invoice("canceled", "accepted"));
        _fake.On(GetPath, CancelFakeFacturapi.Invoice("valid", "rejected"));
        var (data, invoice, note) = Cancelled();
        await Run(data);
        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await Run(data);
        Assert.Equal(EInvoiceStatus.Rejected, note.EInvoice!.Status);

        var again = EInvoiceIssuer.BeginCorrection(data, invoice, note)!;
        Assert.False(again.Stopped);
        again.Complete();
        await Run(data);

        Assert.Equal(2, _fake.To(DeletePath).Count());
        Assert.Equal(EInvoiceStatus.Accepted, note.EInvoice!.Status);
        Assert.NotNull(CfdiCancellation.CancelledOn(invoice.EInvoice!));
    }

    [Fact]
    public async Task Motive01_WaitsForTheReplacement_ThenCancelsQuotingItsFolioFiscal()
    {
        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("canceled", "accepted", motive: "01"));
        var (data, invoice, note) = Cancelled(CorrectionKind.FixDetails, motive: "03");
        var record = note.EInvoice!;
        var replacement = data.GetInvoice(note.ReplacementInvoiceId!)!;
        Assert.Equal((InvoiceStatus.Draft, invoice.Id), (replacement.Status, replacement.EInvoiceDetails!.PrecedingInvoiceId));
        Assert.Equal("01", Request(record).Motive);
        Assert.Null(Request(record).Substitution);

        await Run(data);

        Assert.Empty(_fake.Calls);
        Assert.Equal((EInvoiceStatus.Sending, Says.WaitingForReplacement), (record.Status, record.History.Last().Text));
        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal(Now.AddMinutes(15), item.NextAttemptAt);

        replacement.EInvoice = new EInvoiceRecord { Country = EInvoiceCountry.Mexico, Status = EInvoiceStatus.WaitingToSend };
        _scope.Clock.Advance(TimeSpan.FromMinutes(15));
        await Run(data);
        Assert.Empty(_fake.Calls);
        Assert.Equal(Now.AddMinutes(1), item.NextAttemptAt);
        Assert.Single(record.History, h => h.Text == Says.WaitingForReplacement);

        replacement.EInvoice = StampedRecord(CancelFakeFacturapi.ReplacementId, CancelFakeFacturapi.ReplacementUuid, Now);
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Run(data);

        var call = Assert.Single(_fake.To(DeletePath));
        Assert.Equal($"?motive=01&substitution={CancelFakeFacturapi.ReplacementUuid}", call.Query);
        Assert.Equal(CancelFakeFacturapi.ReplacementUuid, Request(record).Substitution);
        Assert.Equal((EInvoiceStatus.Accepted, FacturapiMessages.Cancelled), (record.Status, record.History.Last().Text));
        Assert.NotNull(CfdiCancellation.CancelledOn(invoice.EInvoice!));
        Assert.Null(CfdiCancellation.CancelledOn(replacement.EInvoice!));
    }

    [Fact]
    public async Task Motive01_WithTheReplacementDeleted_IsRejected()
    {
        var (data, _, note) = Cancelled(CorrectionKind.FixDetails);
        data.Invoices.Remove(data.GetInvoice(note.ReplacementInvoiceId!)!);

        await Run(data);

        Assert.Empty(_fake.Calls);
        Assert.Equal((EInvoiceStatus.Rejected, Says.ReplacementGone), (note.EInvoice!.Status, Assert.Single(note.EInvoice.Problems).Meaning));
    }

    [Fact]
    public async Task AnOutage_IsTriedAgainLater_WithoutAskingTwice()
    {
        var (data, invoice, note) = Cancelled();
        var record = note.EInvoice!;
        _fake.Down = true;

        var pass = await Run(data);

        Assert.Equal(1, pass.TriedAgainLater);
        Assert.Equal((EInvoiceStatus.WaitingToSend, Says.CouldNotReach), (record.Status, record.History.Last().Text));
        Assert.Null(record.Ids.FacturapiId);
        Assert.Equal(1, Assert.Single(data.EInvoiceOutbox!).Attempts);
        Assert.Equal([FacturapiMessages.Stamped], History(invoice.EInvoice!));

        _fake.Down = false;
        _fake.On(DeletePath, (HttpStatusCode.ServiceUnavailable, CancelFakeFacturapi.Error(503, "invoice_cancellation_service_unavailable", "El servicio de cancelación no está disponible.")));
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Run(data);
        Assert.Equal((EInvoiceStatus.WaitingToSend, 2), (record.Status, data.EInvoiceOutbox!.Single().Attempts));

        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("canceled", "accepted"));
        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await Run(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(3, _fake.To(DeletePath).Count());
    }

    [Fact]
    public async Task AnAnswerLostOnTheWay_IsReadBackWithoutCancellingTwice()
    {
        _fake.On(DeletePath, (HttpStatusCode.Conflict, CancelFakeFacturapi.Error(409, "invoice_cancellation_in_progress", "La factura tiene una solicitud de cancelación pendiente.")));
        _fake.On(GetPath, CancelFakeFacturapi.Invoice("valid", "pending"));
        var (data, _, note) = Cancelled();

        await Run(data);

        Assert.Single(_fake.To(DeletePath));
        Assert.Single(_fake.To(GetPath));
        Assert.Equal((EInvoiceStatus.Sending, FacturapiMessages.WaitingForAcceptance), (note.EInvoice!.Status, note.EInvoice.History.Last().Text));
    }

    [Fact]
    public async Task AnOutageWhileFetchingTheAcuse_ReadsTheInvoiceAgainRatherThanCancellingAgain()
    {
        _fake.On(AcusePath, (HttpStatusCode.InternalServerError, CancelFakeFacturapi.Error(500, "internal_error", "Error inesperado.")), (HttpStatusCode.OK, CancelFakeFacturapi.Acuse));
        var (data, invoice, note) = Cancelled();
        var record = note.EInvoice!;

        await Run(data);
        Assert.Equal(Says.CouldNotReach, record.History.Last().Text);
        Assert.Equal(CancelFakeFacturapi.InvoiceId, record.Ids.FacturapiId);
        Assert.Null(CfdiCancellation.CancelledOn(invoice.EInvoice!));

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Run(data);

        Assert.Single(_fake.To(DeletePath));
        Assert.Single(_fake.To(GetPath));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Single(record.Receipts);
        Assert.Single(invoice.EInvoice!.History, h => h.Text == FacturapiMessages.Cancelled);
    }

    [Fact]
    public async Task AnAcuseFacturapiDoesntHave_DoesntHoldTheCancellationUp()
    {
        _fake.On(AcusePath, (HttpStatusCode.BadRequest, CancelFakeFacturapi.Error(400, "invoice_cancellation_receipt_external",
            "El acuse sólo está disponible para CFDI cuya cancelación se solicitó mediante Facturapi.")));
        var (data, invoice, note) = Cancelled();

        await Run(data);

        Assert.Equal(EInvoiceStatus.Accepted, note.EInvoice!.Status);
        Assert.Empty(note.EInvoice.Receipts);
        Assert.NotNull(CfdiCancellation.CancelledOn(invoice.EInvoice!));
    }

    [Theory]
    [InlineData("invoice_not_cancelable", "La factura no puede cancelarse.", Says.NotCancelable)]
    [InlineData("invoice_cancellation_rfc_mismatch", "El RFC no coincide para cancelar la factura.", Says.OtherRfc)]
    [InlineData("invoice_cancellation_failed", "No se pudo cancelar la factura.", Says.Refused)]
    public async Task ARefusal_IsRejectedWithFacturapisWords(string code, string message, string meaning)
    {
        _fake.On(DeletePath, (HttpStatusCode.BadRequest, CancelFakeFacturapi.Error(400, code, message)));
        var (data, invoice, note) = Cancelled();

        await Run(data);

        var record = note.EInvoice!;
        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal((EInvoiceProblemSource.TaxSystem, code, message, meaning), (problem.Source, problem.Code, problem.SystemText, problem.Meaning));
        Assert.Null(record.Ids.FacturapiId);
        Assert.Equal([FacturapiMessages.Stamped], History(invoice.EInvoice!));
    }

    [Fact]
    public async Task WithNoKey_OrAKeyThatCantCancelThisCfdi_ItWaitsWithoutCallingFacturapi()
    {
        var (data, _, note) = Cancelled(key: null);
        await Run(data);
        Assert.Equal((EInvoiceStatus.WaitingToSend, Says.WaitingForKey), (note.EInvoice!.Status, note.EInvoice.History.Last().Text));

        data.Settings.EInvoicing!.Credentials.FacturapiKey = LiveKey;
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Run(data);
        Assert.Equal(Says.KeyDoesNotMatch, note.EInvoice.History.Last().Text);

        data.Settings.EInvoicing.Credentials.FacturapiKey = "sk_user_cancelkit0000000000";
        _scope.Clock.Advance(TimeSpan.FromMinutes(5));
        await Run(data);
        Assert.Equal(FacturapiMessages.KeyRefused, note.EInvoice.History.Last().Text);

        Assert.Empty(_fake.Calls);
    }

    [Fact]
    public async Task AKeyFacturapiTurnsDown_Waits()
    {
        _fake.On(DeletePath, (HttpStatusCode.Unauthorized, CancelFakeFacturapi.Error(401, "authentication_error", "API Key inválida.")));
        var (data, _, note) = Cancelled();

        await Run(data);

        Assert.Equal((EInvoiceStatus.WaitingToSend, FacturapiMessages.KeyRefused), (note.EInvoice!.Status, note.EInvoice.History.Last().Text));
        Assert.Null(note.EInvoice.Ids.FacturapiId);
    }

    [Fact]
    public async Task TheSatStillVerifying_IsCheckedAgainSoon()
    {
        _fake.On(DeletePath, CancelFakeFacturapi.Invoice("valid", "verifying"));
        var (data, _, note) = Cancelled();

        await Run(data);

        Assert.Equal((EInvoiceStatus.Sending, Says.SatChecking), (note.EInvoice!.Status, note.EInvoice.History.Last().Text));
        Assert.Equal(Now.AddMinutes(5), Assert.Single(data.EInvoiceOutbox!).NextAttemptAt);
    }
}
