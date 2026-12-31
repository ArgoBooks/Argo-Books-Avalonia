using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Poland.Ksef;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Poland.PolandTestData;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>A Polish company issues an invoice and a corrective invoice through KSeF and takes in a supplier's invoice, all through the outbox and the real route.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class PolandEndToEndTests : IDisposable
{
    private const string Token = "20270101-EC-1A2B3C4D5E-6F7A8B9C0D-1E|nip-1234563218|exp-20281231|0f1e2d3c4b5a69788796a5b4c3d2e1f0";
    private const string CorrectionKsefNumber = "1234563218-20270310-0200002BC731-5E";
    private const string SupplierKsefNumber = "9999999999-20260215-010000ABCDEF-12";

    private readonly EInvoicingScope _scope = new();
    private readonly FakeKsef _ksef = new();
    private readonly HttpClient _http;

    public PolandEndToEndTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Poland, true);
        _http = new HttpClient(_ksef);
    }

    public void Dispose()
    {
        _http.Dispose();
        _ksef.Dispose();
        _scope.Dispose();
    }

    [Fact]
    public async Task AnInvoiceAndItsCorrection_GoThroughKsef_AndASupplierInvoiceBecomesAnExpense()
    {
        var (data, invoice) = Company();
        (invoice.Subtotal, invoice.TaxAmount, invoice.Total, invoice.Balance) = (340m, 72.2m, 412.2m, 412.2m);
        data.Settings.EInvoicing!.Credentials.KsefToken = Token;
        var outbox = new EInvoiceOutboxService(_scope.Clock, _http);

        EInvoicingKit.Issue(data, invoice);
        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.WaitingToSend, record.Status);

        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal((FakeKsef.KsefNumber, FakeKsef.SessionRef, FakeKsef.InvoiceRef), (record.Ids.KsefNumber, record.Ids.KsefSession, record.Ids.KsefReference));
        Assert.NotNull(record.Ids.KsefAcquiredAt);
        Assert.Equal(KsefQr.FileHash(record.File!), record.Ids.FileHash);
        Assert.Equal(KsefQr.InvoiceUrl(KsefSystem.Test, SellerNip, new DateOnly(2027, 3, 10), record.Ids.FileHash!), record.Ids.QrUrl);
        Assert.Equal(record.File, _ksef.DecryptedInvoice(Assert.Single(_ksef.To("POST", "sessions/online/*/invoices"))));
        Assert.True(EInvoiceLock.IsLocked(invoice));

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        var upo = Assert.Single(record.Receipts);
        Assert.Equal(("UPO", "UPO-" + FakeKsef.KsefNumber + ".xml"), (upo.Kind, upo.FileName));
        Assert.Empty(data.EInvoiceOutbox!);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, EInvoicingKit.IssueDay);
        note.After![0].Quantity = 1;
        var issued = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(issued.Issue.Stopped);
        var correction = note.EInvoice!;
        Assert.Equal(EInvoiceStatus.WaitingToSend, correction.Status);
        var kor = new Fa3Reader().Read(correction.File!);
        Assert.Equal(("KOR", EInvoiceTypeCodes.CreditNote), (kor.Country.Poland!.Kind, kor.TypeCode));
        var cited = Assert.Single(kor.PrecedingInvoices);
        Assert.Equal((FakeKsef.KsefNumber, new Fa3Reader().Read(record.File!).Number), (cited.SystemId, cited.Number));
        Assert.Equal(184.5m, kor.Totals.TaxInclusive);

        _ksef.On("GET", "sessions/*/invoices/*", FakeKsef.InvoiceStatus(200, "Sukces", ksefNumber: CorrectionKsefNumber));
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, CorrectionKsefNumber), (correction.Status, correction.Ids.KsefNumber));
        Assert.Equal(correction.File, _ksef.DecryptedInvoice(_ksef.To("POST", "sessions/online/*/invoices").Last()));
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);
        Assert.Equal("UPO-" + CorrectionKsefNumber + ".xml", Assert.Single(correction.Receipts).FileName);

        var supplierFile = File.ReadAllBytes(EInvoiceTestData.Fixture("Poland", "Samples", "FA3-Przyklad-01.xml"));
        _ksef.On("POST", "invoices/query/metadata", FakeKsef.Ok(new
        {
            hasMore = false, isTruncated = false, permanentStorageHwmDate = "2027-03-10T09:02:00Z", invoices = new[] { SupplierMetadata() }
        }));
        _ksef.On("GET", "invoices/ksef/*", FakeKsef.Bytes(supplierFile));

        var pass = await outbox.RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal((SupplierKsefNumber, "PL9999999999", "ABC AGD sp. z o. o.", "FV2026/02/150", 2051m),
            (item.SystemId, item.SupplierTaxId, item.SupplierName, item.Number, item.Total));
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Equal(supplierFile, item.File);

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices(), Rules, (_, _) => 0.25m);

        var expense = added.Expense;
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
        Assert.Equal(("ABC AGD sp. z o. o.", "PL9999999999", "abc@abc.pl"), (added.NewSupplier!.Name, added.NewSupplier.TaxNumber, added.NewSupplier.Email));
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        Assert.Equal(("FV2026/02/150", new DateTime(2026, 2, 15), "PLN"), (expense.ReferenceNumber, expense.Date, expense.OriginalCurrency));
        Assert.Equal(["lodówka Zimnotech mk1", "wniesienie sprzętu", "promocja lodówka pełna mleka"], expense.LineItems.Select(l => l.Description));
        Assert.Equal([1m, 1m, 1m], expense.LineItems.Select(l => l.Quantity));
        Assert.Equal([1626.01m, 40.65m, 0.95m], expense.LineItems.Select(l => l.UnitPrice));
        Assert.Equal((1667.61m, 383.38m, 2051m), (expense.Amount, expense.TaxAmount, expense.Total));
        Assert.Equal(added.Receipt.Id, expense.ReceiptId);
    }

    private static object SupplierMetadata() => new
    {
        ksefNumber = SupplierKsefNumber,
        invoiceNumber = "FV2026/02/150",
        issueDate = "2026-02-15",
        invoicingDate = "2027-03-10T09:01:00Z",
        acquisitionDate = "2027-03-10T09:01:00Z",
        permanentStorageDate = "2027-03-10T09:01:00Z",
        seller = new { nip = "9999999999", name = "ABC AGD sp. z o. o." },
        buyer = new { identifier = new { type = "Nip", value = SellerNip }, name = "Wisła Usługi Sp. z o.o." },
        netAmount = 1667.61m,
        grossAmount = 2051m,
        vatAmount = 383.38m,
        currency = "PLN",
        invoicingMode = "Online",
        invoiceType = "Vat",
        formCode = new { systemCode = "FA (3)", schemaVersion = "1-0E", value = "FA" },
        isSelfInvoicing = false,
        hasAttachment = false,
        invoiceHash = "hash"
    };
}
