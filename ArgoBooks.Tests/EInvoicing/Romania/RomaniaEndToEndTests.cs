using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Romania.RomaniaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Romania;

/// <summary>A Romanian invoice, its credit note and a supplier's invoice taken through the issuer, the outbox and ANAF's recorded answers from start to finish.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class RomaniaEndToEndTests : IDisposable
{
    private const string Index = "5001120362";
    private const string DownloadId = "3001474424";
    private const string NoteIndex = "5001120363";
    private const string NoteDownloadId = "3001474425";
    private const string SupplierIndex = "5001120370";
    private const string SupplierMessage = "3001474430";
    private readonly EInvoicingScope _scope = new();
    private readonly bool _certificateRelease = EInvoicingRelease.RomaniaCertificate;
    private readonly FakeAnaf _anaf = new();
    private readonly FakeCertificates _certificates = new(Certificate());

    public RomaniaEndToEndTests()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Romania, true);
        EInvoiceModules.Override(EInvoiceCountry.Romania, new RomaniaModule(_certificates, (_, context) => context.Http));
    }

    public void Dispose()
    {
        EInvoicingRelease.RomaniaCertificate = _certificateRelease;
        EInvoiceModules.Override(EInvoiceCountry.Romania, null);
        _scope.Dispose();
    }

    private EInvoiceOutboxService Outbox() => new(_scope.Clock, _anaf.Client());

    private static string Query(Uri url, string name) =>
        url.Query.TrimStart('?').Split('&').Select(p => p.Split('=')).Where(p => p[0] == name).Select(p => Uri.UnescapeDataString(p[1])).SingleOrDefault() ?? string.Empty;

    [Fact]
    public async Task AnInvoiceAndItsCreditNote_AreAcceptedByAnaf_AndASuppliersInvoiceBecomesAnExpense()
    {
        EInvoicingRelease.RomaniaCertificate = true;
        var data = Company(EInvoiceRouteChoice.Live, _certificates.Certificate.Thumbprint);
        data.Settings.EInvoicing!.Romania!.FetchIncoming = false;
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceRouteKind.Direct, EInvoiceStatus.WaitingToSend, "FCT/2027/0001"), (record.Route, record.Status, invoice.InvoiceNumber));

        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(Index));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, Index), (record.Status, record.Ids.AnafUploadIndex));
        Assert.Equal(record.File, _anaf.Calls("upload").Single().Body);
        Assert.True(EInvoiceLock.IsLocked(invoice));

        var signed = SignedZip(Index, record.File!);
        _anaf.Answer("stareMesaj", State(AnafState.Accepted, DownloadId)).Answer("descarcare", signed);
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, Index, DownloadId), (record.Status, record.Ids.AnafUploadIndex, record.Ids.AnafDownloadId));
        var receipt = Assert.Single(record.Receipts);
        Assert.Equal(("ZIP", DownloadId + ".zip"), (receipt.Kind, receipt.FileName));
        Assert.Equal(signed, receipt.Content);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(data.EInvoiceOutbox!);

        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, IssueDay.AddDays(1));
        note.After![0].Quantity = 1;
        var corrected = EInvoiceCorrections.Issue(data, invoice, note);
        Assert.False(corrected.Issue.Stopped, string.Join(", ", corrected.Issue.Problems.Select(p => p.Code)));
        var noteRecord = note.EInvoice!;
        Assert.Equal((EInvoiceTypeCodes.CreditNote, DownloadId), (corrected.Issue.Document!.TypeCode, note.OriginalSystemId));

        _anaf.Answer("validare", ValidatorOk).Answer("upload", UploadOk(NoteIndex));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Sending, NoteIndex), (noteRecord.Status, noteRecord.Ids.AnafUploadIndex));
        Assert.EndsWith("/validare/FCN", _anaf.Calls("validare").Last().Url.AbsolutePath);
        Assert.Equal(("CN", Cui), (Query(_anaf.Calls("upload").Last().Url, "standard"), Query(_anaf.Calls("upload").Last().Url, "cif")));

        var noteSigned = SignedZip(NoteIndex, noteRecord.File!);
        _anaf.Answer("stareMesaj", State(AnafState.Accepted, NoteDownloadId)).Answer("descarcare", noteSigned);
        _scope.Clock.Advance(TimeSpan.FromMinutes(1));
        await Outbox().RunAsync(data);

        Assert.Equal((EInvoiceStatus.Accepted, NoteDownloadId), (noteRecord.Status, noteRecord.Ids.AnafDownloadId));
        Assert.Equal(noteSigned, Assert.Single(noteRecord.Receipts).Content);
        Assert.Equal(NoteIndex, Query(_anaf.Calls("stareMesaj").Last().Url, "id_incarcare"));
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Empty(data.EInvoiceOutbox!);

        var (supplierInvoice, supplierFile) = SupplierInvoice();
        data.Settings.EInvoicing.Romania.FetchIncoming = true;
        _anaf.Answer("listaMesajeFactura", Messages((SupplierMessage, AnafMessage.ReceivedInvoice, SupplierIndex)))
            .Answer("descarcare", SignedZip(SupplierIndex, supplierFile));

        var pass = await Outbox().RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal((SupplierMessage, "Transilvania Cloud SRL", "RO24681357", 1040.60m, "RON"), (item.SystemId, item.SupplierName, item.SupplierTaxId, item.Total, item.Currency));

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices());

        var expense = added.Expense;
        var supplier = Assert.Single(data.Suppliers);
        Assert.Equal((supplier.Id, "Transilvania Cloud SRL", "RO24681357"), (expense.SupplierId, supplier.Name, supplier.TaxNumber));
        Assert.Equal((860m, 180.60m, 1040.60m, "RON", supplierInvoice.InvoiceNumber), (expense.Amount, expense.TaxAmount, expense.Total, expense.OriginalCurrency, expense.ReferenceNumber));
        Assert.Equal([("Găzduire cloud", 2m, 400m), ("Domeniu .ro", 1m, 60m)], expense.LineItems.Select(l => (l.Description, l.Quantity, l.UnitPrice)));
        Assert.Equal((IncomingEInvoiceStatus.AddedAsExpense, expense.Id), (item.Status, item.ExpenseId));
    }

    [Fact]
    public async Task OnTheFileRoute_TheCheckedFileIsSavedForSpv_AndTheInvoiceStaysOpen()
    {
        var data = Company();
        data.Settings.EInvoicing!.Romania!.FetchIncoming = false;
        var invoice = Invoice(data);
        EInvoicingKit.Issue(data, invoice);
        _anaf.Answer("validare", ValidatorOk);

        await Outbox().RunAsync(data);

        var record = invoice.EInvoice!;
        Assert.Equal((EInvoiceStatus.Exported, EInvoiceRouteKind.FileExport, "FCT_2027_0001.xml"), (record.Status, record.Route, record.FileName));
        Assert.Equal(record.File, _anaf.Calls("validare").Single().Body);
        Assert.Empty(_anaf.Calls("upload"));
        Assert.False(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(EInvoiceSchemas.Ubl(record.File!));
    }

    // A supplier's invoice to this company, written by the supplier's own Argo Books, standing in for the file inside ANAF's ZIP.
    private static (Invoice Invoice, byte[] File) SupplierInvoice()
    {
        var supplier = Company();
        var company = supplier.Settings.Company;
        company.Name = "Transilvania Cloud SRL";
        company.Address = "Strada Republicii 15";
        company.PostalCode = "400015";
        company.EInvoicing!.LegalRegistrationId = "J12/555/2019";
        company.SalesTaxRegistrations.Single().Number = "RO24681357";
        var customer = supplier.Customers.Single();
        customer.CompanyName = "Carpați Soft SRL";
        customer.Name = "Ion Popescu";
        customer.TaxNumber = "RO" + Cui;
        customer.Address = new Address { Street = "Strada Memorandumului 28", City = "Cluj-Napoca", ZipCode = "400114", State = "Cluj", Country = "Romania" };

        var invoice = new Invoice
        {
            Id = "SUP-1",
            InvoiceNumber = "#SUP-1",
            CustomerId = "CUS-1",
            IssueDate = IssueDay.AddDays(-2),
            DueDate = IssueDay.AddDays(28),
            OriginalCurrency = "RON",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Găzduire cloud", Quantity = 2, UnitPrice = 400m, TaxCodeId = "RO:standard" },
                new LineItem { Description = "Domeniu .ro", Quantity = 1, UnitPrice = 60m, TaxCodeId = "RO:standard" }
            ],
            Subtotal = 860m,
            TaxAmount = 180.60m,
            Total = 1040.60m,
            Balance = 1040.60m
        };
        EInvoicingKit.Issue(supplier, invoice);
        return (invoice, invoice.EInvoice!.File!);
    }
}
