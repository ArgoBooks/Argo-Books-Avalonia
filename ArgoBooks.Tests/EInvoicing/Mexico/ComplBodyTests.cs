using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.ComplTestKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The CFDI de pago body a payment on a stamped PPD invoice gets, checked against Facturapi's payment receipt guide and the SAT's complemento de pagos 2.0 rules.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ComplBodyTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    private static decimal Number(JsonNode? node) => node!.GetValue<decimal>();

    [Fact]
    public void OnePayment_PaysTheWholeTotalAsItsBalanceBefore_AndCarriesItsShareOfIva()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1", reference: "SPEI 7781203");

        var record = MexicoComplements.Issue(data, payment)!;

        Assert.Equal((EInvoiceStatus.WaitingToSend, EInvoiceFormat.Cfdi40, EInvoiceRouteKind.Provider, EInvoiceEnvironment.Test),
            (record.Status, record.Format, record.Route, record.Environment));
        Assert.Same(record, payment.EInvoice);
        Assert.Equal("PAY-1-pago.json", record.FileName);
        Assert.Equal(new DateTime(2027, 4, 5).AddDays(1).AddTicks(-1), record.Deadline);
        Assert.Equal((EInvoiceResults.Issued, EInvoiceHistoryState.Waiting), (record.History[^1].Text, record.History[^1].State));

        var body = JsonNode.Parse(record.File)!;
        Assert.Equal("P", body["type"]!.GetValue<string>());
        Assert.Equal("""{"legal_name":"XENON INDUSTRIAL ARTICLES","tax_id":"XIA190128J61","tax_system":"601","address":{"zip":"76343"}}""",
            body["customer"]!.ToJsonString());
        Assert.Equal("pago", body["complements"]![0]!["type"]!.GetValue<string>());
        var key = body["idempotency_key"]!.GetValue<string>();
        Assert.Equal(32, key.Length);
        Assert.Equal(key, body["external_id"]!.GetValue<string>());

        var paid = PaymentNode(record.File!);
        Assert.Equal(("03", "MXN", "2027-03-01T12:00:00", "SPEI 7781203"),
            (paid["payment_form"]!.GetValue<string>(), paid["currency"]!.GetValue<string>(), paid["date"]!.GetValue<string>(), paid["numOperacion"]!.GetValue<string>()));
        Assert.Null(paid["exchange"]);
        var related = Related(record.File!);
        Assert.Equal((InvoiceUuid, 100m, 1, 345.60m, "MXN"),
            (related["uuid"]!.GetValue<string>(), Number(related["amount"]), related["installment"]!.GetValue<int>(), Number(related["last_balance"]),
                related["currency"]!.GetValue<string>()));
        Assert.Equal("""[{"base":86.21,"type":"IVA","rate":0.16,"factor":"Tasa","withholding":false}]""", related["taxes"]!.ToJsonString());

        var item = Assert.Single(data.EInvoiceOutbox!);
        Assert.Equal((EInvoiceDocumentKind.PaymentComplement, "PAY-1", EInvoiceCountry.Mexico, EInvoiceOutboxAction.Send, record.Deadline),
            (item.DocumentKind, item.DocumentId, item.Country, item.Action, item.Deadline));
    }

    [Fact]
    public void SeveralInstalments_ChainTheirNumbersAndBalances()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var first = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"))!;
        var second = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 5), "PAY-2"))!;
        var third = MexicoComplements.Issue(data, Pay(data, invoice, 145.60m, new DateTime(2027, 3, 8), "PAY-3"))!;

        (int, decimal, decimal, decimal) Figures(EInvoiceRecord record)
        {
            var related = Related(record.File!);
            return (related["installment"]!.GetValue<int>(), Number(related["last_balance"]), Number(related["amount"]), Number(related["taxes"]![0]!["base"]));
        }

        // The guide's own example: a payment of 100 as the second instalment owes 245.60 before it and carries a base of 86.21.
        Assert.Equal((1, 345.60m, 100m, 86.21m), Figures(first));
        Assert.Equal((2, 245.60m, 100m, 86.21m), Figures(second));
        Assert.Equal((3, 145.60m, 145.60m, 125.52m), Figures(third));
        Assert.Equal(3, data.EInvoiceOutbox!.Count);
        Assert.Equal((4, 0m), MexicoComplements.Figures(data, invoice, []));
    }

    [Fact]
    public void AnEarlierPaymentWithoutAComplement_StillCountsAsAnInstalment()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        Pay(data, invoice, 100m, new DateTime(2027, 2, 25), "PAY-0");

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"))!;

        var related = Related(record.File!);
        Assert.Equal((2, 245.60m), (related["installment"]!.GetValue<int>(), Number(related["last_balance"])));
    }

    [Fact]
    public void SendingARefusedComplementAgain_KeepsItsPlaceInTheChainAndItsKey()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"));
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 5), "PAY-2");
        var refused = MexicoComplements.Issue(data, payment)!;
        refused.Status = EInvoiceStatus.Rejected;
        var key = CfdiComplement.KeyOf(refused.File);
        MexicoComplements.Issue(data, Pay(data, invoice, 50m, new DateTime(2027, 3, 8), "PAY-3"));

        payment.Amount = 90m;
        var again = MexicoComplements.Issue(data, payment)!;

        Assert.NotSame(refused, again);
        var related = Related(again.File!);
        Assert.Equal((2, 245.60m, 90m), (related["installment"]!.GetValue<int>(), Number(related["last_balance"]), Number(related["amount"])));
        Assert.Equal(key, CfdiComplement.KeyOf(again.File));
        Assert.Equal((2, EInvoiceResults.SentAgain), (again.FileCount, again.History[^1].Text));
        Assert.Single(data.EInvoiceOutbox!, i => i.DocumentId == "PAY-2");
    }

    [Fact]
    public void AComplementThatEndedFailedWithFacturapi_GoesAgainUnderANewKey()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var failed = MexicoComplements.Issue(data, payment)!;
        failed.Status = EInvoiceStatus.Rejected;
        failed.Ids.FacturapiId = ComplementId;

        var again = MexicoComplements.Issue(data, payment)!;

        Assert.NotEqual(CfdiComplement.KeyOf(failed.File), CfdiComplement.KeyOf(again.File));
        Assert.Null(again.Ids.FacturapiId);
    }

    [Fact]
    public void OnePaymentOverSeveralInvoices_IsOneComplementRelatingEachStampedPpdInvoice()
    {
        var data = Company();
        var first = StampedInvoice(data);
        var second = StampedInvoice(data, "INV-MX-2", "A-0043", SecondUuid, subtotal: 1000m, tax: 160m);
        var paidInOne = StampedInvoice(data, "INV-MX-3", "A-0044", "0E7B4A9D-2C6F-4F1E-A3B8-6D5C9E0F1A27", method: SatCatalogs.PaidInOne);
        var holder = Pay(data, first, 345.60m, new DateTime(2027, 3, 1), "PAY-1", groupId: "PAY-1");
        var part = Pay(data, second, 500m, new DateTime(2027, 3, 1), "PAY-2", groupId: "PAY-1");
        Pay(data, paidInOne, 200m, new DateTime(2027, 3, 1), "PAY-3", groupId: "PAY-1");

        var record = MexicoComplements.Issue(data, part)!;

        Assert.Same(record, holder.EInvoice);
        Assert.Null(part.EInvoice);
        Assert.Same(holder, MexicoComplements.HolderOf(data, part));
        Assert.Equal(new[] { InvoiceUuid, SecondUuid }, CfdiComplement.UuidsIn(record.File));
        var paidSecond = Related(record.File!, 1);
        Assert.Equal((1, 1160m, 500m, 431.03m),
            (paidSecond["installment"]!.GetValue<int>(), Number(paidSecond["last_balance"]), Number(paidSecond["amount"]), Number(paidSecond["taxes"]![0]!["base"])));
        Assert.Equal("PAY-1", Assert.Single(data.EInvoiceOutbox!).DocumentId);
        Assert.Same(holder, Assert.Single(MexicoComplements.StandingOn(data, second)));
    }

    [Fact]
    public void ThePaymentForm_IsTheOneChosen_OrTheOneThePaymentMethodNames()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var chosen = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1", PaymentMethod.CreditCard);
        chosen.MexicoPaymentForm = "28";
        var cash = Pay(data, invoice, 100m, new DateTime(2027, 3, 2), "PAY-2", PaymentMethod.Cash);
        cash.MexicoPaymentForm = SatCatalogs.NotYetKnown;

        Assert.Equal("28", PaymentNode(MexicoComplements.Issue(data, chosen)!.File!)["payment_form"]!.GetValue<string>());
        Assert.Equal("01", PaymentNode(MexicoComplements.Issue(data, cash)!.File!)["payment_form"]!.GetValue<string>());
    }

    [Fact]
    public void TheCustomersCurrentRegimenAndPostalCode_WinOverTheStampedOnes()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        data.Customers[0].EInvoicing!.MexicoPostalCode = "76000";
        data.Customers[0].EInvoicing!.MexicoRegimenFiscal = "626";

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"))!;

        var customer = JsonNode.Parse(record.File)!["customer"]!;
        Assert.Equal(("626", "76000", "XENON INDUSTRIAL ARTICLES"),
            (customer["tax_system"]!.GetValue<string>(), customer["address"]!["zip"]!.GetValue<string>(), customer["legal_name"]!.GetValue<string>()));
    }

    [Fact]
    public void APaymentInDollars_CarriesThePesosPerDollar()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        invoice.OriginalCurrency = "USD";
        var receipt = invoice.EInvoice!.Receipts[0];
        receipt.Content = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(receipt.Content).Replace("Moneda=\"MXN\"", "Moneda=\"USD\" TipoCambio=\"17.2500\""));

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"), exchange: 17.254321m)!;

        var paid = PaymentNode(record.File!);
        Assert.Equal(("USD", 17.254321m, "USD"), (paid["currency"]!.GetValue<string>(), Number(paid["exchange"]), Related(record.File!)["currency"]!.GetValue<string>()));
    }

    [Fact]
    public void APaymentDatedAhead_WaitsInTheOutboxForItsDay()
    {
        var data = Company();
        var invoice = StampedInvoice(data);

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 4, 1), "PAY-1"))!;

        Assert.Equal("2027-04-01T12:00:00", PaymentNode(record.File!)["date"]!.GetValue<string>());
        Assert.True(Assert.Single(data.EInvoiceOutbox!).NextAttemptAt > new DateTime(2027, 3, 31));
        Assert.Equal(new DateTime(2027, 5, 5).AddDays(1).AddTicks(-1), record.Deadline);
    }

    [Fact]
    public void APaymentOfMoreThanIsOwed_IsStoppedWithWhatToFix_AndNotQueued()
    {
        var data = Company();
        var invoice = StampedInvoice(data);

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 400m, new DateTime(2027, 3, 1), "PAY-1"))!;

        Assert.Equal(EInvoiceStatus.Rejected, record.Status);
        var problem = Assert.Single(record.Problems);
        Assert.Equal(("ARGO-MX-PAGO-SALDO", EInvoiceProblemSource.Check, MexicoComplements.MoreThanOwedMeaning), (problem.Code, problem.Source, problem.Meaning));
        Assert.Null(record.File);
        Assert.Empty(data.EInvoiceOutbox ?? []);
        Assert.NotNull(record.Deadline);
    }

    [Fact]
    public void AnInvoiceWithoutItsStampedXml_StopsTheComplement()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        invoice.EInvoice!.Receipts.Clear();

        var record = MexicoComplements.Issue(data, Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1"))!;

        Assert.Equal(("ARGO-MX-PAGO-XML", EInvoiceStatus.Rejected), (Assert.Single(record.Problems).Code, record.Status));
    }

    [Fact]
    public void NoComplement_ForAnInvoicePaidInOne_ARefund_OrWhileCfdisAreOff()
    {
        var data = Company();
        var paidInOne = StampedInvoice(data, method: SatCatalogs.PaidInOne);
        Assert.Null(MexicoComplements.Issue(data, Pay(data, paidInOne, 100m, new DateTime(2027, 3, 1), "PAY-1")));

        var paidLater = StampedInvoice(data, "INV-MX-2", "A-0043", SecondUuid);
        var refund = Pay(data, paidLater, -50m, new DateTime(2027, 3, 1), "PAY-2");
        refund.IsRefund = true;
        Assert.Null(MexicoComplements.Issue(data, refund));

        EInvoicingRelease.Set(EInvoiceCountry.Mexico, false);
        Assert.Null(MexicoComplements.Issue(data, Pay(data, paidLater, 100m, new DateTime(2027, 3, 1), "PAY-3")));
        Assert.Empty(data.EInvoiceOutbox ?? []);
    }

    [Fact]
    public void AStampedComplement_IsNeverReplaced()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var stamped = MexicoComplements.Issue(data, payment)!;
        stamped.Status = EInvoiceStatus.Accepted;
        data.EInvoiceOutbox!.Clear();

        payment.Amount = 90m;

        Assert.Same(stamped, MexicoComplements.Issue(data, payment));
        Assert.Empty(data.EInvoiceOutbox);
        Assert.True(MexicoComplements.HasGone([payment]));
    }

    [Fact]
    public void MovingThePaymentToAnInvoicePaidInOne_TakesTheWaitingComplementOut()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var paidInOne = StampedInvoice(data, "INV-MX-2", "A-0043", SecondUuid, method: SatCatalogs.PaidInOne);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var record = MexicoComplements.Issue(data, payment)!;

        payment.InvoiceId = paidInOne.Id;

        Assert.Null(MexicoComplements.Issue(data, payment));
        Assert.Equal((EInvoiceStatus.NotNeeded, EInvoiceResults.Withdrawn), (record.Status, record.History[^1].Text));
        Assert.Empty(data.EInvoiceOutbox!);
    }

    [Fact]
    public void ASnapshot_PutsTheRecordAndTheOutboxBackForUndo()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1");
        var before = MexicoComplements.Snapshot(data, [payment]);
        MexicoComplements.Issue(data, payment);
        var after = MexicoComplements.Snapshot(data, [payment]);

        before.Restore(data);
        Assert.Null(payment.EInvoice);
        Assert.Empty(data.EInvoiceOutbox!);

        after.Restore(data);
        Assert.NotNull(payment.EInvoice);
        Assert.Single(data.EInvoiceOutbox!);
    }
}
