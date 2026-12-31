using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Hungary.NavTestKit;

namespace ArgoBooks.Tests.EInvoicing.Hungary;

/// <summary>A Hungarian company reports an invoice and a change to it to NAV and takes in a supplier's invoice, all through the outbox and the real route.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class HungaryEndToEndTests : IDisposable
{
    private static readonly Lazy<SalesTaxRulesService> Rules = new(() => SalesTaxTestRules.Service("HU"));

    private readonly EInvoicingScope _scope = new();
    private readonly FakeNav _nav = new();

    public HungaryEndToEndTests() => EInvoicingRelease.Set(EInvoiceCountry.Hungary, true);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task AnInvoiceAndItsChange_AreReportedToNav_AndASupplierInvoiceBecomesAnExpense()
    {
        var data = Company();
        var invoice = Invoice(data);
        var outbox = new EInvoiceOutboxService(_scope.Clock, _nav.Client());

        EInvoicingKit.Issue(data, invoice);
        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.WaitingToSend, record.Status);
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ManageResponse("TXINV0001"))
            .Answer("queryTransactionStatus", StatusResponse("DONE"));

        await outbox.RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, "TXINV0001"), (record.Status, record.Ids.NavTransactionId));
        Assert.NotNull(record.Ids.NavRequestId);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        var sent = Operation(0);
        Assert.Equal("CREATE", sent.Operation);
        Assert.Equal(record.File, sent.Data);

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        var receipt = Assert.Single(record.Receipts);
        Assert.Equal(("queryTransactionStatus", "NAV_TXINV0001.xml", "DONE"), (receipt.Kind, receipt.FileName, receipt.Summary));
        Assert.Equal("TXINV0001", _nav.Bodies("queryTransactionStatus").Single().Root!.Descendants(NavXml.ApiNs + "transactionId").Single().Value);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(data.EInvoiceOutbox!);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay);
        note.After![0].Quantity = 1;
        var issued = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(issued.Issue.Stopped);
        var change = note.EInvoice!;
        Assert.Equal((EInvoiceStatus.WaitingToSend, (int?)1), (change.Status, change.Ids.NavModificationIndex));
        _nav.Answer("tokenExchange", TokenResponse()).Answer("manageInvoice", ManageResponse("TXMOD0001"))
            .Answer("queryTransactionStatus", StatusResponse("DONE"));

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, "TXMOD0001"), (change.Status, change.Ids.NavTransactionId));
        var modification = Operation(1);
        Assert.Equal("MODIFY", modification.Operation);
        Assert.Equal(change.File, modification.Data);
        var reported = new NavInvoiceDataReader().Read(modification.Data);
        Assert.Equal((invoice.InvoiceNumber, (int?)1), (Assert.Single(reported.PrecedingInvoices).Number, reported.Country.Hungary!.ModificationIndex));

        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await outbox.RunAsync(data);

        Assert.Equal(EInvoiceStatus.Accepted, change.Status);
        Assert.Equal("NAV_TXMOD0001.xml", Assert.Single(change.Receipts).FileName);
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);

        var supplierFile = File.ReadAllBytes(Fixture("Data", "Belfoldi termekertekesites.xml"));
        _nav.Answer("queryInvoiceDigest", DigestResponse()).Answer("queryInvoiceData", DataResponse(supplierFile));

        var pass = await outbox.RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(("99999999/2021/000123", "99999999", "Értékesítő Kft", "2021/000123", 6157040m),
            (item.SystemId, item.SupplierTaxId, item.SupplierName, item.Number, item.Total));
        Assert.Equal(IncomingEInvoiceStatus.New, item.Status);
        Assert.Equal(supplierFile, item.File);

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices(), Rules.Value, (_, _) => 0.0028m);

        var expense = added.Expense;
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
        Assert.Equal(("Értékesítő Kft", "99999999"), (added.NewSupplier!.Name, added.NewSupplier.TaxNumber));
        Assert.Equal(("Budapest", "1234"), (added.NewSupplier.Address.City, added.NewSupplier.Address.ZipCode));
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        Assert.Equal(("2021/000123", new DateTime(2021, 5, 15), "HUF"), (expense.ReferenceNumber, expense.Date, expense.OriginalCurrency));
        Assert.Equal(["Hűtött házi sertés (fél)", "Érlelt szalámi", "Árengedmény", "Kenőmájas"], expense.LineItems.Select(l => l.Description));
        Assert.Equal([1500m, 1600m, 1600m, 40m], expense.LineItems.Select(l => l.Quantity));
        Assert.Equal([400m, 3000m, -300m, 800m], expense.LineItems.Select(l => l.UnitPrice));
        Assert.All(expense.LineItems, l => Assert.Equal("KGM", l.UnitCode));
        Assert.Equal((4952000m, 1205040m, 6157040m), (expense.Amount, expense.TaxAmount, expense.Total));
    }

    /// <summary>The operation and invoice data of the <paramref name="index"/>th manageInvoice request NAV received.</summary>
    private (string Operation, byte[] Data) Operation(int index)
    {
        var api = NavXml.ApiNs;
        var body = _nav.Bodies("manageInvoice").ElementAt(index).Root!;
        var operation = body.Descendants(api + "invoiceOperation").Single(e => e.Element(api + "index") != null);
        return (operation.Element(api + "invoiceOperation")!.Value, Convert.FromBase64String(operation.Element(api + "invoiceData")!.Value));
    }

    private static string DigestResponse() => Response("QueryInvoiceDigestResponse",
        "<invoiceDigestResult><currentPage>1</currentPage><availablePage>1</availablePage><invoiceDigest>" +
        "<invoiceNumber>2021/000123</invoiceNumber><invoiceOperation>CREATE</invoiceOperation><invoiceCategory>NORMAL</invoiceCategory>" +
        "<invoiceIssueDate>2021-05-15</invoiceIssueDate><supplierTaxNumber>99999999</supplierTaxNumber><supplierName>Értékesítő Kft</supplierName>" +
        "<customerTaxNumber>12345678</customerTaxNumber><currency>HUF</currency><invoiceNetAmount>4952000.00</invoiceNetAmount>" +
        "<invoiceVatAmount>1205040.00</invoiceVatAmount><insDate>2027-03-10T08:00:00.000Z</insDate></invoiceDigest></invoiceDigestResult>");

    private static string DataResponse(byte[] invoiceData) => Response("QueryInvoiceDataResponse",
        $"<invoiceDataResult><invoiceData>{Convert.ToBase64String(invoiceData)}</invoiceData><auditData><insdate>2027-03-10T08:00:00.000Z</insdate>" +
        "<insCusUser>supplier01</insCusUser><source>MGM</source><transactionId>TXSUP</transactionId><index>1</index>" +
        "<originalRequestVersion>3.0</originalRequestVersion></auditData><compressedContentIndicator>false</compressedContentIndicator></invoiceDataResult>");
}
