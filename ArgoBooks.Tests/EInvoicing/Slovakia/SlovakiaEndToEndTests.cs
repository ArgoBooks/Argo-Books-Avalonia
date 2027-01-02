using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Checks;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Slovak;
using ArgoBooks.Core.EInvoicing.Syntax;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.EInvoicing.German;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Slovakia.SlovakiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Slovakia;

/// <summary>Slovakia from issue to delivery against B2Brouter's recorded answers: the Peppol files Argo writes, a credit note and a supplier's invoice.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SlovakiaEndToEndTests : IDisposable
{
    private const string CreditNoteId = "4053101";
    private readonly EInvoicingScope _scope = new();
    private readonly FakeB2Brouter _fake = new();
    private readonly List<string> _errors = [];

    public SlovakiaEndToEndTests() => EInvoicingRelease.Set(EInvoiceCountry.Slovakia, true);

    public void Dispose() => _scope.Dispose();

    [Fact]
    public async Task TheInvoice_ItsCreditNote_AndItsCorrectedInvoice_AreValidUbl_AndReadBackAsMade()
    {
        var data = Company();
        var invoice = Invoice(data);
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "OBJ-2027-031" };
        var issue = EInvoicingKit.Issue(data, invoice);
        var read = ReadsBackAsMade(issue.Document!, invoice.EInvoice!);
        Assert.Equal(("OBJ-2027-031", "0245:" + SellerDic, "0245:" + BuyerDic), (read.OrderReference, read.Seller.ElectronicAddress?.ToString(), read.Buyer.ElectronicAddress?.ToString()));
        await DeliverAsync(Outbox(), data);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(5));
        note.After![0].Quantity = 0;
        note.ReasonText = "Konzultácie sa nekonali";
        var credit = EInvoiceCorrections.Issue(data, invoice, note).Issue;
        Assert.False(credit.Stopped, string.Join(", ", credit.Problems.Select(p => p.Code)));
        var creditRead = ReadsBackAsMade(credit.Document!, note.EInvoice!);
        Assert.Equal((EInvoiceTypeCodes.CreditNote, "FA/2027/0001", new DateOnly(2027, 3, 10), 184.5m),
            (creditRead.TypeCode, creditRead.PrecedingInvoices.Single().Number, creditRead.PrecedingInvoices.Single().IssueDate, creditRead.Totals.Payable));

        var fix = EInvoiceCorrections.Start(data, invoice, CorrectionKind.FixDetails, IssueDay.AddDays(6));
        fix.ReasonText = "Nesprávna adresa odberateľa";
        var corrected = EInvoiceCorrections.Issue(data, invoice, fix).Issue;
        Assert.False(corrected.Stopped, string.Join(", ", corrected.Problems.Select(p => p.Code)));
        Assert.Equal(EInvoiceTypeCodes.Corrected, ReadsBackAsMade(corrected.Document!, fix.EInvoice!).TypeCode);
    }

    [Fact]
    public async Task AnInvoiceAndItsCreditNote_AreDeliveredThroughB2Brouter_AndASuppliersInvoiceBecomesAnExpense()
    {
        var data = Company();
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        var record = invoice.EInvoice!;
        Assert.Equal(EInvoiceStatus.WaitingToSend, record.Status);
        var outbox = Outbox();

        await RunAsync(outbox, data);
        Assert.Equal(EInvoiceStatus.Sending, record.Status);
        _scope.Clock.Advance(TimeSpan.FromMinutes(3));
        await RunAsync(outbox, data);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(FakeB2Brouter.InvoiceId, record.Ids.B2BrouterId);
        Assert.False(string.IsNullOrEmpty(record.Ids.Uuid));
        Assert.Equal(record.File, Assert.Single(_fake.To("POST /accounts/12345/invoices/import")).Body);
        Assert.Contains(record.History, h => h.Text == B2BrouterMessages.Delivered);
        Assert.True(EInvoiceLock.IsLocked(invoice));

        _fake.On("POST /accounts/12345/invoices/import", (HttpStatusCode.Created, FakeB2Brouter.Invoice("new", id: CreditNoteId)));
        _fake.On("POST /invoices/send_invoice/" + CreditNoteId, (HttpStatusCode.NoContent, null));
        _fake.On("GET /invoices/" + CreditNoteId, FakeB2Brouter.Invoice("sent", id: CreditNoteId));
        _scope.Clock.Advance(TimeSpan.FromDays(5));
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(5));
        note.After![0].Quantity = 0;
        note.ReasonText = "Konzultácie sa nekonali";
        var issued = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(issued.Issue.Stopped, string.Join(", ", issued.Issue.Problems.Select(p => p.Code)));

        await RunAsync(outbox, data);
        _scope.Clock.Advance(TimeSpan.FromMinutes(3));
        await RunAsync(outbox, data);

        Assert.Equal(EInvoiceStatus.Accepted, note.EInvoice!.Status);
        Assert.Equal(CreditNoteId, note.EInvoice.Ids.B2BrouterId);
        Assert.True(EInvoiceLock.IsLocked(note));
        var upload = _fake.To("POST /accounts/12345/invoices/import").Last();
        Assert.Equal(note.EInvoice.File, upload.Body);
        Assert.Equal(EInvoiceTypeCodes.CreditNote, Value(upload.Text, "CreditNoteTypeCode"));
        var payment = issued.Books!.Books.CreditPayment!;
        Assert.Equal((true, -184.5m), (payment.IsCreditNote, payment.Amount));
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);

        var supplier = Document();
        (supplier.Seller, supplier.Buyer) = (supplier.Buyer, supplier.Seller);
        supplier.Seller.Name = "Dodávateľ s.r.o.";
        supplier.Number = "DF-2027-15";
        _fake.On("GET /accounts/12345/invoices", FakeB2Brouter.Received(("105332", "DF-2027-15")));
        _fake.On("GET /invoices/105332/as/original", Encoding.UTF8.GetString(UblWriter.Write(supplier, EInvoiceProfile.PeppolBis)));

        var pass = await RunAsync(outbox, data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices(), SalesTaxTestRules.Service("SK"), (_, _) => 1.08m);
        var expense = added.Expense;
        Assert.Equal("Dodávateľ s.r.o.", added.NewSupplier!.Name);
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        Assert.Equal([("Konzultácie", 1m, 150m), ("Licencia", 1m, 50m)], expense.LineItems.Select(l => (l.Description, l.Quantity, l.UnitPrice)));
        Assert.Equal((200m, 46m, 246m, "SK:standard", "DF-2027-15"), (expense.Amount, expense.TaxAmount, expense.Total, expense.TaxCodeId, expense.ReferenceNumber));
        Assert.Equal(added.Receipt.Id, expense.ReceiptId);
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
    }

    private EInvoiceOutboxService Outbox() => new(_scope.Clock, new HttpClient(_fake), (e, what) => _errors.Add($"{what}: {e.Message}"));

    private async Task<EInvoiceOutboxPass> RunAsync(EInvoiceOutboxService outbox, CompanyData data, bool fetchNow = false)
    {
        var pass = await outbox.RunAsync(data, fetchNow);
        Assert.Empty(_errors);
        return pass;
    }

    private async Task DeliverAsync(EInvoiceOutboxService outbox, CompanyData data)
    {
        await RunAsync(outbox, data);
        _scope.Clock.Advance(TimeSpan.FromMinutes(3));
        await RunAsync(outbox, data);
    }

    // The specification and process identifiers are left out, since the writer adds them and the made document leaves them to it.
    private static EInvoiceDocument ReadsBackAsMade(EInvoiceDocument made, EInvoiceRecord record)
    {
        Assert.Empty(EInvoiceSchemas.Ubl(record.File!));
        var read = EInvoiceModules.TryRead(record.File!, record.FileName)!;
        Assert.Equal(ReadBackLines.Of(made), ReadBackLines.Of(read));
        return read;
    }
}
