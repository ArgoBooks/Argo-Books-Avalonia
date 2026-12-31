using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.ComplTestKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The outbox finds a payment complement's record on its payment, drops it when the payment is gone and warns before the SAT's limit.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ComplOutboxTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task TheOutbox_SendsThePaymentsOwnRecordAndFile()
    {
        var module = _scope.Use(EInvoiceCountry.Mexico);
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var record = MexicoComplements.Issue(data, payment)!;
        module.Route.OnSend = (_, _) => Task.FromResult(new EInvoiceRouteResult
        {
            Status = EInvoiceStatus.Accepted, Ids = new EInvoiceIdentifiers { Uuid = ComplementUuid }, HistoryText = FacturapiMessages.PaymentComplementStamped
        });

        var pass = await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);

        var sent = Assert.Single(module.Route.Sent);
        Assert.Equal((EInvoiceDocumentKind.PaymentComplement, "PAY-1"), (sent.Kind, sent.DocumentId));
        Assert.Same(record, sent.Record);
        Assert.Equal(record.File, sent.File.Content);
        Assert.Equal((1, EInvoiceStatus.Accepted, ComplementUuid), (pass.Accepted, record.Status, record.Ids.Uuid));
        Assert.Equal(InvoiceUuid, invoice.EInvoice!.Ids.Uuid);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task ADeletedPayment_TakesItsComplementOutOfTheOutbox()
    {
        var module = _scope.Use(EInvoiceCountry.Mexico);
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        MexicoComplements.Issue(data, payment);
        data.Payments.Remove(payment);

        await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);

        Assert.Empty(module.Route.Sent);
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public async Task AComplementStillWaitingADayBeforeTheFifth_IsWarnedAboutOnce()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        MexicoComplements.Issue(data, payment);
        data.EInvoiceOutbox!.Clear();
        _scope.Clock.Now = new DateTimeOffset(2027, 4, 5, 6, 0, 0, TimeSpan.Zero);

        var pass = await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);
        var again = await new EInvoiceOutboxService(_scope.Clock).RunAsync(data);

        var warning = Assert.Single(pass.Warnings);
        Assert.Equal((EInvoiceDocumentKind.PaymentComplement, "PAY-1", "A-0042", payment.EInvoice!.Deadline!.Value),
            (warning.Kind, warning.DocumentId, warning.Number, warning.Deadline));
        Assert.Empty(again.Warnings);
    }
}
