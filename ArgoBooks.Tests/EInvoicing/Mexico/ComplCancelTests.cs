using System.Net;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.ComplTestKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>Cancelling a stamped payment complement with motive 02 before its payment is deleted, against Facturapi's three documented outcomes.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ComplCancelTests : IDisposable
{
    private const string Cfdi = "/v2/invoices/" + ComplementId;

    private readonly EInvoicingScope _scope = new();
    private readonly ComplFakeFacturapi _fake = new();

    public void Dispose() => _scope.Dispose();

    private static (CompanyData Data, Payment Payment) Stamped()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var record = MexicoComplements.Issue(data, payment)!;
        record.Status = EInvoiceStatus.Accepted;
        record.Ids.FacturapiId = ComplementId;
        record.Ids.Uuid = ComplementUuid;
        return (data, payment);
    }

    [Fact]
    public async Task ACancelledComplement_IsNotedAsCancelled()
    {
        var (data, payment) = Stamped();
        _fake.On("GET " + Cfdi, (HttpStatusCode.OK, ComplTestKit.Cfdi("valid")));
        _fake.On("DELETE " + Cfdi, (HttpStatusCode.OK, ComplTestKit.Cfdi("canceled", cancellation: "accepted")));

        var result = await MexicoComplements.CancelAsync(data, payment, new HttpClient(_fake));

        Assert.Equal(ComplementCancelOutcome.Cancelled, result.Outcome);
        Assert.EndsWith("?motive=02", Assert.Single(_fake.To("DELETE " + Cfdi)).PathAndQuery);
        Assert.True(MexicoComplements.IsCancelled(payment.EInvoice!));
        Assert.Empty(MexicoComplements.StandingOn(data, data.Invoices[0]));
    }

    [Fact]
    public async Task ACancellationTheCustomerHasToAccept_WaitsAndIsntAskedTwice()
    {
        var (data, payment) = Stamped();
        _fake.On("GET " + Cfdi, (HttpStatusCode.OK, ComplTestKit.Cfdi("valid")), (HttpStatusCode.OK, ComplTestKit.Cfdi("valid", cancellation: "pending")));
        _fake.On("DELETE " + Cfdi, (HttpStatusCode.OK, ComplTestKit.Cfdi("valid", cancellation: "pending")));

        var first = await MexicoComplements.CancelAsync(data, payment, new HttpClient(_fake));
        var second = await MexicoComplements.CancelAsync(data, payment, new HttpClient(_fake));

        Assert.Equal((ComplementCancelOutcome.WaitingForCustomer, ComplementCancelOutcome.WaitingForCustomer), (first.Outcome, second.Outcome));
        Assert.Single(_fake.To("DELETE " + Cfdi));
        var history = payment.EInvoice!.History;
        Assert.Equal(1, history.Count(h => h.Text == FacturapiMessages.CancelRequested));
        Assert.Equal((FacturapiMessages.WaitingForAcceptance, EInvoiceHistoryState.Waiting), (history[^1].Text, history[^1].State));
        Assert.False(MexicoComplements.IsCancelled(payment.EInvoice));
    }

    [Fact]
    public async Task ARefusalOrAnOutage_LeavesTheComplementStanding()
    {
        var (data, payment) = Stamped();
        _fake.On("GET " + Cfdi, (HttpStatusCode.OK, ComplTestKit.Cfdi("valid")));
        _fake.On("DELETE " + Cfdi, (HttpStatusCode.BadRequest, """
            {"ok":false,"message":"El CFDI no se puede cancelar.","status":400,"code":"invoice_cancellation_error"}
            """));

        var refused = await MexicoComplements.CancelAsync(data, payment, new HttpClient(_fake));
        _fake.Fail("GET " + Cfdi);
        var unreachable = await MexicoComplements.CancelAsync(data, payment, new HttpClient(_fake));

        Assert.Equal((ComplementCancelOutcome.Refused, "El CFDI no se puede cancelar."), (refused.Outcome, refused.Message));
        Assert.Equal(ComplementCancelOutcome.Unreachable, unreachable.Outcome);
        Assert.False(MexicoComplements.IsCancelled(payment.EInvoice!));
        Assert.Equal(EInvoiceStatus.Accepted, payment.EInvoice!.Status);
    }
}
