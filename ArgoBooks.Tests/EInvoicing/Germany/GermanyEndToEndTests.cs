using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Tests.EInvoicing.Italian;
using ArgoBooks.Tests.Services.EInvoicing;
using MimeKit;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.German;

/// <summary>Germany from issue to the saved file in each format, a credit note, and a supplier's invoice from the watched mailbox.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class GermanyEndToEndTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly Func<bool>? _unlocked = GermanyModule.MailboxUnlocked;
    private readonly List<string> _errors = [];

    public GermanyEndToEndTests() => EInvoicingRelease.Set(EInvoiceCountry.Germany, true);

    public void Dispose()
    {
        GermanyModule.MailboxUnlocked = _unlocked;
        EInvoiceModules.Override(EInvoiceCountry.Germany, null);
        _scope.Dispose();
    }

    [Theory]
    [InlineData(GermanEInvoiceFormat.XRechnungUbl)]
    [InlineData(GermanEInvoiceFormat.XRechnungCii)]
    [InlineData(GermanEInvoiceFormat.Zugferd)]
    public void TheInvoiceAndItsCreditNote_AreSchemaValid_AndReadBackAsMade(GermanEInvoiceFormat format)
    {
        using var test = new GermanTestData(format);
        test.Invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { OrderReference = "BE-2027-031" };

        var issue = EInvoicingKit.Issue(test.Data, test.Invoice);
        var read = ReadsBackAsMade(format, issue.Document!, test.Invoice.EInvoice!);
        Assert.Equal(("04011000-12345-34", "BE-2027-031", "DE123456789", "DE987654321"), (read.BuyerReference, read.OrderReference, read.Seller.VatId, read.Buyer.VatId));

        var note = CreditNote(test);
        var credit = EInvoiceCorrections.Issue(test.Data, test.Invoice, note).Issue;
        Assert.False(credit.Stopped, string.Join(", ", credit.Problems.Select(p => p.Code)));
        var creditRead = ReadsBackAsMade(format, credit.Document!, note.EInvoice!);
        Assert.Equal((EInvoiceTypeCodes.CreditNote, issue.Document!.Number, "Fachbuch zurückgegeben"),
            (creditRead.TypeCode, creditRead.PrecedingInvoices.Single().Number, creditRead.CorrectionReason));
    }

    [Fact]
    public async Task AnInvoiceAndItsCreditNote_AreMadeAndSaved_AndASuppliersMailedInvoiceBecomesAnExpense()
    {
        using var test = new GermanTestData();
        var server = WatchedMailbox(test);
        var issue = EInvoicingKit.Issue(test.Data, test.Invoice);
        var record = test.Invoice.EInvoice!;

        Assert.Equal((EInvoiceStatus.Accepted, EInvoiceRouteKind.FileExport), (record.Status, record.Route));
        Assert.Equal(record.File, File.ReadAllBytes(GermanFiles.PathOf(test.Data, record)!));
        Assert.True(EInvoiceLock.IsLocked(test.Invoice));
        Assert.Empty(test.Data.EInvoiceOutbox ?? []);
        var outbox = new EInvoiceOutboxService(_scope.Clock, logError: (e, what) => _errors.Add($"{what}: {e.Message}"));
        Assert.Equal(0, (await RunAsync(outbox, test.Data)).IncomingAdded);
        Assert.Equal(EInvoiceStatus.Accepted, record.Status);

        _scope.Clock.Advance(TimeSpan.FromDays(5));
        var note = CreditNote(test);
        var issued = EInvoiceCorrections.Issue(test.Data, test.Invoice, note);
        Assert.False(issued.Issue.Stopped, string.Join(", ", issued.Issue.Problems.Select(p => p.Code)));

        var made = note.EInvoice!;
        Assert.Equal(EInvoiceStatus.Accepted, made.Status);
        Assert.True(EInvoiceLock.IsLocked(note));
        Assert.Equal([EInvoiceResults.FileMade, GermanFiles.SavedText], made.History.Select(h => h.Text));
        Assert.NotEqual(record.FileName, made.FileName);
        Assert.Equal(made.File, File.ReadAllBytes(GermanFiles.PathOf(test.Data, made)!));
        Assert.Equal(issue.Document!.Number, EInvoiceModules.TryRead(made.File!, made.FileName)!.PrecedingInvoices.Single().Number);
        var payment = issued.Books!.Books.CreditPayment!;
        Assert.Equal((true, -note.Total), (payment.IsCreditNote, payment.Amount));
        Assert.Empty(test.Data.EInvoiceOutbox ?? []);

        server.Inbox.Add(SupplierMail(GermanIncomingTests.SupplierZugferd()));
        var pass = await RunAsync(outbox, test.Data, fetchNow: true);

        Assert.Equal(1, pass.IncomingAdded);
        var item = Assert.Single(test.Data.IncomingEInvoices!);
        Assert.Equal((IncomingEInvoiceSource.Email, EInvoiceSourceFormat.Zugferd, "Rechnung 4711.pdf"), (item.Source, item.Format, item.FileName));
        var added = IncomingExpenses.Add(test.Data, item, new IncomingExpenseChoices(), EInvoiceTestData.Options.Rules, (_, _) => 1.08m);
        var expense = added.Expense;
        Assert.Equal("Holzhandel Weber GmbH", added.NewSupplier!.Name);
        Assert.Equal(added.NewSupplier.Id, expense.SupplierId);
        Assert.Equal([("Beratung", 2m, 495m, "DE:standard"), ("Fachbuch", 1m, 20m, "DE:reduced")],
            expense.LineItems.Select(l => (l.Description, l.Quantity, l.UnitPrice, l.TaxCodeId)));
        Assert.Equal((1010m, 10m, 5m, 188.56m, 1193.56m), (expense.Amount, expense.Discount, expense.Fee, expense.TaxAmount, expense.Total));
        Assert.Equal(item.Number, expense.ReferenceNumber);
        Assert.Equal(added.Receipt.Id, expense.ReceiptId);
        Assert.Equal(IncomingEInvoiceStatus.AddedAsExpense, item.Status);
    }

    private static CorrectionNote CreditNote(GermanTestData test)
    {
        var note = EInvoiceCorrections.Start(test.Data, test.Invoice, CorrectionKind.CreditPart, EInvoicingKit.IssueDay.AddDays(5));
        note.After![1].Quantity = 0;
        note.ReasonText = "Fachbuch zurückgegeben";
        return note;
    }

    // The specification and process identifiers are left out, since the writer adds them and the made document leaves them to it.
    private static EInvoiceDocument ReadsBackAsMade(GermanEInvoiceFormat format, EInvoiceDocument made, EInvoiceRecord record)
    {
        var file = record.File!;
        Assert.Empty(format switch
        {
            GermanEInvoiceFormat.XRechnungUbl => EInvoiceSchemas.Ubl(file),
            GermanEInvoiceFormat.XRechnungCii => EInvoiceSchemas.Cii(file),
            _ => EInvoiceSchemas.Cii(Assert.Single(PdfEmbeddedFiles.Read(file)).Content)
        });
        var read = EInvoiceModules.TryRead(file, record.FileName)!;
        Assert.Equal(ReadBackLines.Of(made), ReadBackLines.Of(read));
        return read;
    }

    private async Task<EInvoiceOutboxPass> RunAsync(EInvoiceOutboxService outbox, CompanyData data, bool fetchNow = false)
    {
        var pass = await outbox.RunAsync(data, fetchNow);
        Assert.Empty(_errors);
        return pass;
    }

    /// <summary>Turns on the mailbox watch against a fake server that already holds a letter with no invoice in it.</summary>
    private static FakeMailServer WatchedMailbox(GermanTestData test)
    {
        var login = $"eingang-{Guid.NewGuid():N}@nordwind.example";
        test.Settings.WatchMailbox = true;
        test.Settings.MailboxAddress = login;
        test.Settings.ImapHost = "imap.nordwind.example";
        test.Data.Settings.EInvoicing!.Credentials.MailboxPassword = "Postfach-2027!";
        var server = new FakeMailServer { User = login, Password = "Postfach-2027!" };
        var letter = new MimeMessage { Subject = "Willkommen", Date = new DateTimeOffset(2027, 3, 9, 8, 0, 0, TimeSpan.Zero), Body = new TextPart("plain") { Text = "Guten Tag." } };
        letter.From.Add(MailboxAddress.Parse("info@holzhandel-weber.example"));
        letter.To.Add(MailboxAddress.Parse(login));
        server.Inbox.Add(letter);
        EInvoiceModules.Override(EInvoiceCountry.Germany, new GermanyModule(server.Connect));
        GermanyModule.MailboxUnlocked = () => true;
        return server;
    }

    private MimeMessage SupplierMail(byte[] pdf)
    {
        var attachment = new MimePart("application/pdf")
        {
            Content = new MimeContent(new MemoryStream(pdf)),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = "Rechnung 4711.pdf"
        };
        var message = new MimeMessage
        {
            Subject = "Rechnung 4711",
            Date = _scope.Clock.GetUtcNow(),
            Body = new Multipart("mixed") { new TextPart("plain") { Text = "Anbei unsere Rechnung." }, attachment }
        };
        message.From.Add(MailboxAddress.Parse("rechnung@holzhandel-weber.example"));
        message.To.Add(MailboxAddress.Parse("eingang@nordwind.example"));
        return message;
    }
}
