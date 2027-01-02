using System.Text;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Sync;
using ArgoBooks.Tests.Mobile.V2;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Mexico.ComplTestKit;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>The phone snapshot carries a payment but nothing of its payment complement: no CFDI file, folio fiscal, key or stamped XML.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ComplSnapshotTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void ThePhoneSnapshot_LeavesThePaymentComplementOut()
    {
        var data = Company();
        var invoice = StampedInvoice(data);
        var payment = Pay(data, invoice, 100m, new DateTime(2027, 3, 1), "PAY-1", reference: "SPEI 7781203");
        payment.MexicoPaymentForm = "03";
        var record = MexicoComplements.Issue(data, payment)!;
        record.Status = EInvoiceStatus.Accepted;
        record.Ids.FacturapiId = ComplementId;
        record.Ids.Uuid = ComplementUuid;
        record.Receipts.Add(new EInvoiceReceipt { Kind = CfdiComplement.ReceiptKind, FileName = ComplementUuid + ".xml", Content = Encoding.UTF8.GetBytes(StampedComplementXml) });

        var json = Encoding.UTF8.GetString(SnapshotBuilderV2.Serialize(SnapshotBuilderV2.Build(data, SnapshotV2TestSupport.Context(SalesTaxRulesService.BuiltInOnly()))));

        Assert.Contains("PAY-1", json);
        foreach (var value in new[] { ComplementId, ComplementUuid, CfdiComplement.KeyOf(record.File)!, "complements", "related_documents", "TipoDeComprobante",
                     "mexicoPaymentForm", Convert.ToBase64String(record.File!), "sk_test_" })
            Assert.DoesNotContain(value, json, StringComparison.OrdinalIgnoreCase);
    }
}
