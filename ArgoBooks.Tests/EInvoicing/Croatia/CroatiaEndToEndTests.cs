using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Croatian;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Croatia.CroatiaBusinessKit;

namespace ArgoBooks.Tests.EInvoicing.Croatia;

/// <summary>A Croatian eRačun, its credit note, a supplier's eRačun and a consumer invoice taken through the issuer, the outbox and FINA's and CIS's recorded answers.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class CroatiaEndToEndTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly FakeCroatia _fake = new();

    public CroatiaEndToEndTests() => EInvoicingRelease.Set(EInvoiceCountry.Croatia, true);

    public void Dispose() => _scope.Dispose();

    private EInvoiceOutboxService Outbox() => new(_scope.Clock, new HttpClient(_fake));

    [Fact]
    public async Task AnERacunAndItsCreditNote_AreDeliveredThroughFina_AndASuppliersERacunBecomesAnExpense()
    {
        var data = Business();
        var invoice = Invoice();
        IssueAsSent(data, invoice);
        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceRouteKind.Provider, EInvoiceStatus.WaitingToSend, EInvoiceFormat.UblHrCius, "1/ZG1/1"), (record.Route, record.Status, record.Format, invoice.InvoiceNumber));

        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, "81234", CroatiaRoute.SentThroughFina), (record.Status, record.Ids.FinaElectronicId, record.History.Last().Text));
        Assert.Contains(Convert.ToBase64String(record.File!), Assert.Single(_fake.To("SendB2BOutgoingInvoice")).Body);
        Assert.Contains("vrstaERacuna>I<", Assert.Single(_fake.To("8509")).Body);
        Assert.Equal(["fina.xml", "cis.xml"], record.Receipts.Select(r => r.FileName));
        Assert.Equal(CroatiaRoute.FiscalReceipt, record.Receipts[1].Kind);
        Assert.True(EInvoiceLock.IsLocked(invoice));

        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, "81234", CroatiaRoute.Delivered), (record.Status, record.Ids.FinaElectronicId, record.History.Last().Text));
        Assert.Single(_fake.To("GetB2BOutgoingInvoiceStatus"));
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(data.EInvoiceOutbox!);

        _fake.On("SendB2BOutgoingInvoice", FakeCroatia.FinaSent(81235));
        var (note, noteIssue) = Correct(data, invoice, CorrectionKind.CreditPart, 1);
        var noteRecord = note.EInvoice!;
        Assert.Equal((EInvoiceTypeCodes.CreditNote, "81234"), (noteIssue.Document!.TypeCode, note.OriginalSystemId));

        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, "81235"), (noteRecord.Status, noteRecord.Ids.FinaElectronicId));
        var sentNote = _fake.To("SendB2BOutgoingInvoice").Last().Body;
        Assert.Contains("CreditNoteEnvelope", sentNote);
        Assert.Contains(Convert.ToBase64String(noteRecord.File!), sentNote);

        _scope.Clock.Advance(TimeSpan.FromHours(1));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, CroatiaRoute.Delivered), (noteRecord.Status, noteRecord.History.Last().Text));
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Empty(data.EInvoiceOutbox!);

        _fake.On("GetB2BIncomingInvoiceList", FakeCroatia.FinaList(555));
        _fake.On("GetB2BIncomingInvoice", FakeCroatia.FinaIncoming(555, SupplierERacun()));
        data.Settings.EInvoicing!.Croatia!.FetchIncoming = true;

        var pass = await Outbox().RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(("555", "Dobavljač d.o.o.", CroatiaTestKit.BuyerOib, "1/ST1/1", 475m, "EUR", IncomingEInvoiceStatus.New),
            (item.SystemId, item.SupplierName, item.SupplierTaxId, item.Number, item.Total, item.Currency, item.Status));
        Assert.Single(_fake.To("8509"), c => c.Body.Contains("vrstaERacuna>U<", StringComparison.Ordinal));
        Assert.Contains("RECEIVING_CONFIRMED", Assert.Single(_fake.To("ChangeB2BIncomingInvoiceStatus")).Body);

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices());

        var expense = added.Expense;
        var supplier = Assert.Single(data.Suppliers);
        Assert.Equal((supplier.Id, "Dobavljač d.o.o.", CroatiaTestKit.BuyerOib, "Split"), (expense.SupplierId, supplier.Name, supplier.TaxNumber, supplier.Address.City));
        Assert.Equal((380m, 95m, 475m, "EUR", "1/ST1/1"), (expense.Amount, expense.TaxAmount, expense.Total, expense.OriginalCurrency, expense.ReferenceNumber));
        Assert.Equal([("Web hosting", 12m, 25m), ("Tehnička podrška", 2m, 40m)], expense.LineItems.Select(l => (l.Description, l.Quantity, l.UnitPrice)));
        Assert.Equal((IncomingEInvoiceStatus.AddedAsExpense, expense.Id), (item.Status, item.ExpenseId));
    }

    [Fact]
    public async Task AConsumerInvoice_IsFiscalisedByCis_AndKeepsItsZkiAndJir()
    {
        var data = Business();
        data.Customers.Add(new Customer { Id = "CUS-2", Name = "Ivan Horvat" });
        var invoice = Invoice();
        invoice.CustomerId = "CUS-2";

        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        Assert.True(issue.NeedsAnswerBeforePrinting);
        await issue.SendBeforePrintingAsync(TimeSpan.FromSeconds(30), new HttpClient(_fake));
        invoice.Status = InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Accepted, EInvoiceFormat.CisRacun, FakeCroatia.Jir), (record.Status, record.Format, record.Ids.Jir));
        Assert.Matches("^[0-9a-f]{32}$", record.Ids.Zki);
        Assert.Contains("jir=" + FakeCroatia.Jir, record.Ids.QrUrl);
        Assert.Equal("jir.xml", Assert.Single(record.Receipts).FileName);
        Assert.Contains($"<tns:ZastKod>{record.Ids.Zki}</tns:ZastKod>", Assert.Single(_fake.To("racuni")).Body);
        Assert.True(issue.KeepsNumber);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(data.EInvoiceOutbox ?? []);
    }

    // A supplier's eRačun to this company, written by the supplier's own Argo Books, standing in for the file FINA hands over.
    private static byte[] SupplierERacun()
    {
        var supplier = Business(EInvoiceRouteChoice.FileExport);
        var company = supplier.Settings.Company;
        company.Name = "Dobavljač d.o.o.";
        company.Address = "Obala 5";
        company.City = "Split";
        company.PostalCode = "21000";
        company.EInvoicing!.NationalTaxId = CroatiaTestKit.BuyerOib;
        company.SalesTaxRegistrations.Single().Number = "HR" + CroatiaTestKit.BuyerOib;
        supplier.Settings.EInvoicing!.Croatia!.CurrentPremises = "ST1";
        var customer = supplier.Customers.Single();
        customer.CompanyName = "Test d.o.o.";
        customer.Name = "Ana Kovač";
        customer.TaxNumber = "HR" + CroatiaTestKit.SellerOib;
        customer.Address = new Address { Street = "Ilica 1", City = "Zagreb", ZipCode = "10000", Country = "Croatia" };
        supplier.Products.Add(new Product { Id = "PRD-4", Name = "Web hosting", ItemType = "Service", KpdCode = "63.10.12" });

        var invoice = new Invoice
        {
            Id = "SUP-1",
            InvoiceNumber = "#SUP-1",
            CustomerId = "CUS-1",
            IssueDate = IssueDay.AddDays(-2),
            DueDate = IssueDay.AddDays(28),
            OriginalCurrency = "EUR",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Web hosting", ProductId = "PRD-4", Quantity = 12, UnitPrice = 25m, TaxCodeId = "HR:standard" },
                new LineItem { Description = "Tehnička podrška", ProductId = "PRD-2", Quantity = 2, UnitPrice = 40m, TaxCodeId = "HR:standard" }
            ],
            Subtotal = 380m,
            TaxAmount = 95m,
            Total = 475m,
            Balance = 475m
        };
        IssueAsSent(supplier, invoice);
        return invoice.EInvoice!.File!;
    }
}
