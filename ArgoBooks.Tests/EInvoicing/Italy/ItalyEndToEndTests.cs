using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Italian;

/// <summary>An Italian business from issuing to SdI's receipt, through its PEC mailbox and through the saved file, with a credit note and a supplier's invoice.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class ItalyEndToEndTests : IDisposable
{
    private const string AssignedSdiAddress = "sdi23@pec.fatturapa.it";
    private const string FilePattern = @"^IT01234567897_[0-9A-Z]{5}\.xml$";

    private readonly EInvoicingScope _scope = new();
    private readonly bool _pecWasOn = EInvoicingRelease.ItalyPec;
    private readonly FakeMailServer _server = new();

    public ItalyEndToEndTests()
    {
        EInvoiceMailbox.ForgetAll();
        EInvoicingRelease.Set(EInvoiceCountry.Italy, true);
        EInvoicingRelease.ItalyPec = true;
        EInvoiceModules.Override(EInvoiceCountry.Italy, ItalyTestData.Module(_server.Connect));
    }

    public void Dispose()
    {
        EInvoicingRelease.ItalyPec = _pecWasOn;
        EInvoiceModules.Override(EInvoiceCountry.Italy, null);
        EInvoiceMailbox.ForgetAll();
        _scope.Dispose();
    }

    private DateTime Now => _scope.Clock.GetUtcNow().UtcDateTime;

    private static (CompanyData Data, Invoice Invoice) Company(EInvoiceRouteChoice route)
    {
        var (data, invoice) = ItalyTestData.Company();
        data.Invoices.Clear();
        var settings = ItalyTestData.Settings(data);
        settings.Route = route;
        // A host no other test uses keeps this mailbox apart from the messages other tests' fake servers left in the read cache.
        settings.ImapHost = "imaps.end-to-end.pec.example";
        invoice.IssueDate = EInvoicingKit.IssueDay;
        invoice.DueDate = EInvoicingKit.IssueDay.AddDays(30);
        return (data, invoice);
    }

    /// <summary>SdI's delivery receipt for one of the business's files, with the file's own hash and the identifier SdI gave it.</summary>
    private static (string Name, byte[] Content) Delivered(EInvoiceRecord record, string sdiId) =>
        (record.FileName!.Replace(".xml", "_RC_001.xml"),
            Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(SdiReceiptTests.Receipt("RC", record.FileName!, record.File)).Replace(">724999<", $">{sdiId}<")));

    [Fact]
    public async Task ThroughThePecMailbox_AnInvoiceAndItsCreditNoteAreAcceptedAndASupplierInvoiceBecomesAnExpense()
    {
        var (data, invoice) = Company(EInvoiceRouteChoice.Live);
        var outbox = new EInvoiceOutboxService(_scope.Clock);

        var record = EInvoicingKit.Issue(data, invoice).Record!;
        Assert.Equal((EInvoiceRouteKind.Mailbox, EInvoiceFormat.FatturaPa), (record.Route, record.Format));
        Assert.Matches(FilePattern, record.FileName);
        Assert.Empty(ItalyTestData.Validate(record.File!));

        await outbox.RunAsync(data);
        Assert.Equal(EInvoiceStatus.Sending, record.Status);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        var sent = Assert.Single(_server.Sent);
        Assert.Equal([ItalyPecRoute.FirstSdiAddress], sent.To);
        Assert.Equal(record.FileName, sent.Message.Attachments.OfType<MimeKit.MimePart>().Single().FileName);

        _server.Inbox.Add(ItalyPecRouteTests.FromSdi("Consegna file", Delivered(record, "724999")));
        await ItalyPecRoute.CheckMailboxNowAsync(data, outbox);

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal(("724999", ItalyPecRoute.FirstSdiAddress), (record.Ids.SdiIdentifier, record.Ids.SdiPecAddress));
        Assert.Contains(record.Receipts, r => r.FileName == record.FileName!.Replace(".xml", "_RC_001.xml"));
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(data.EInvoiceOutbox ?? []);
        Assert.Equal(AssignedSdiAddress, ItalyTestData.Settings(data).SdiAddress);

        Assert.True(EInvoiceCorrections.CanCorrect(invoice));
        var note = EInvoiceCorrections.Start(data, invoice, CorrectionKind.CreditPart, EInvoicingKit.IssueDay);
        note.After![0].Quantity = 0;
        var issued = EInvoiceCorrections.Issue(data, invoice, note, ItalyTestData.Rules);
        Assert.False(issued.Issue.Stopped);
        var credit = note.EInvoice!;
        Assert.Matches(FilePattern, credit.FileName);
        Assert.NotEqual(record.FileName, credit.FileName);
        var creditFile = new FatturaPaReader().Read(credit.File!);
        Assert.Equal(("TD04", EInvoiceTypeCodes.CreditNote), (creditFile.Country.Italy!.DocumentType, creditFile.TypeCode));
        var original = new FatturaPaReader().Read(record.File!);
        Assert.Equal((original.Number, (DateOnly?)original.IssueDate), (Assert.Single(creditFile.PrecedingInvoices).Number, creditFile.PrecedingInvoices[0].IssueDate));
        Assert.Equal((1800m, 2196m), (creditFile.Totals.TaxExclusive, creditFile.Totals.Payable));

        await outbox.RunAsync(data);
        Assert.Equal(EInvoiceStatus.Sending, credit.Status);
        Assert.Equal([AssignedSdiAddress], _server.Sent[1].To);

        _server.Inbox.Add(ItalyPecRouteTests.FromSdi("Consegna file", Delivered(credit, "725006")));
        await ItalyPecRoute.CheckMailboxNowAsync(data, outbox);

        Assert.Equal(EInvoiceStatus.Accepted, credit.Status);
        Assert.Equal("725006", credit.Ids.SdiIdentifier);
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Equal(("724999", EInvoiceStatus.Accepted), (record.Ids.SdiIdentifier, record.Status));
        Assert.Empty(data.EInvoiceOutbox ?? []);

        var supplierFile = ItalyTestData.FixtureBytes("ITHVQWPH73P42H501Y_00023.xml");
        var metadata = Encoding.UTF8.GetBytes(File.ReadAllText(ItalyTestData.Fixture("ITHVQWPH73P42H501Y_00022_MT_001.xml"))
            .Replace("ITHVQWPH73P42H501Y_00022.xml", "ITHVQWPH73P42H501Y_00023.xml").Replace(">724999<", ">731205<"));
        _server.Inbox.Add(ItalyPecRouteTests.FromSdi("Invio file 731205",
            ("ITHVQWPH73P42H501Y_00023.xml", supplierFile), ("ITHVQWPH73P42H501Y_00023_MT_001.xml", metadata)));
        var pass = await outbox.RunAsync(data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(data.IncomingEInvoices!);
        Assert.Equal(("731205", "WINPHON HIVEQ", "IT23333330589", "9876", 921.10m), (item.SystemId, item.SupplierName, item.SupplierTaxId, item.Number, item.Total));

        var added = IncomingExpenses.Add(data, item, new IncomingExpenseChoices(), ItalyTestData.Rules, (_, _) => 1.08m);
        var expense = added.Expense;
        Assert.Equal(("WINPHON HIVEQ", "IT23333330589"), (added.NewSupplier!.Name, added.NewSupplier.TaxNumber));
        Assert.Equal(("Via del Melo 131", "Roma", "00100"), (added.NewSupplier.Address.Street, added.NewSupplier.Address.City, added.NewSupplier.Address.ZipCode));
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        Assert.Equal([("Sedie PC", 10m, 38m), ("Pedane poggiapiedi", 10m, 37.5m)], expense.LineItems.Select(l => (l.Description, l.Quantity, l.UnitPrice)).ToArray());
        Assert.Equal((755m, 166.10m, 921.10m), (expense.Amount, expense.TaxAmount, expense.Total));
        Assert.Equal(("9876", new DateTime(2018, 5, 14)), (expense.ReferenceNumber, expense.Date));
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
    }

    [Fact]
    public void ThroughTheSavedFile_AnInvoiceMarkedSentIsAcceptedWhenSdisReceiptIsAdded()
    {
        var (data, invoice) = Company(EInvoiceRouteChoice.FileExport);

        var record = EInvoicingKit.Issue(data, invoice).Record!;

        Assert.Equal((EInvoiceRouteKind.FileExport, EInvoiceStatus.Exported), (record.Route, record.Status));
        Assert.Matches(FilePattern, record.FileName);
        Assert.Empty(ItalyTestData.Validate(record.File!));
        Assert.False(EInvoiceLock.IsLocked(invoice));
        Assert.DoesNotContain(data.EInvoiceOutbox ?? [], i => i.DocumentId == invoice.Id && i.Action == EInvoiceOutboxAction.Send);

        Assert.True(ItalyReceipts.MarkSent(data, record, Now));
        Assert.Equal(EInvoiceStatus.Sending, record.Status);
        Assert.True(EInvoiceLock.IsLocked(invoice));

        var (receiptName, receipt) = Delivered(record, "724999");
        Assert.Equal(SdiReceiptAdded.Added, ItalyReceipts.AddReceipt(data, record, receipt, receiptName, Now));

        Assert.Equal(EInvoiceStatus.Accepted, record.Status);
        Assert.Equal("724999", record.Ids.SdiIdentifier);
        Assert.True(EInvoiceLock.IsLocked(invoice));
        Assert.Empty(_server.Sent);
    }
}
