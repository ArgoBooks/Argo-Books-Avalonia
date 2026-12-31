using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Nav;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The e-invoice details window: what it shows for each state, and what its buttons do, with every file, clipboard and tax system call replaced.</summary>
public sealed class EInvoiceDetailsModalViewModelTests : ModalViewModelTestBase, IDisposable
{
    private static readonly DateTime Now = new(2027, 3, 12, 10, 0, 0, DateTimeKind.Utc);

    private readonly EInvoicingScope _scope = new();
    private readonly List<Invoice> _corrected = [];
    private readonly Action<Invoice>? _priorCorrection = App.OpenEInvoiceCorrection;
    private readonly List<(string Name, byte[] Content)> _saved = [];
    private readonly List<string> _copied = [];
    private readonly List<string> _annulments = [];

    public EInvoiceDetailsModalViewModelTests()
    {
        App.OpenEInvoiceCorrection = _corrected.Add;
    }

    public new void Dispose()
    {
        App.OpenEInvoiceCorrection = _priorCorrection;
        _scope.Dispose();
        base.Dispose();
    }

    private EInvoiceDetailsModalViewModel Window() => new(() => Now)
    {
        SaveFile = (name, content) =>
        {
            _saved.Add((name, content));
            return Task.FromResult(true);
        },
        OpenFile = (name, content) =>
        {
            _saved.Add((name, content));
            return Task.CompletedTask;
        },
        CopyText = text =>
        {
            _copied.Add(text);
            return Task.FromResult(true);
        },
        RenderQr = _ => null,
        RunOutbox = () => Task.CompletedTask,
        RequestAnnulment = (_, _, number, code, reason) =>
        {
            _annulments.Add($"{number} {code} {reason}");
            return Task.FromResult(new NavAnnulmentResult(true, null, "Annulment asked for", []));
        },
        CheckMailboxNow = _ => throw new InvalidOperationException("No mailbox in tests.")
    };

    private Invoice Issued(EInvoiceCountry country, string companyCountry, EInvoiceStatus status)
    {
        _scope.Use(country);
        Company.Settings.Company.Country = companyCountry;
        (Company.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(country).Enabled = true;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Kowalski Sp. z o.o.", TaxNumber = "5260250274" });
        var invoice = EInvoicingKit.Invoice(Company);
        EInvoicingKit.Issue(Company, invoice);
        invoice.EInvoice!.Status = status;
        invoice.EInvoice.DecidedAt = new DateTime(2027, 3, 10, 10, 42, 0, DateTimeKind.Utc);
        return invoice;
    }

    private static List<string> Keys(EInvoiceDetailsModalViewModel window) => window.Actions.Select(a => a.Key).ToList();

    [Fact]
    public void AnAcceptedPolishInvoice_ShowsItsKsefNumberAndQr_AndOffersACorrectiveInvoice()
    {
        var invoice = Issued(EInvoiceCountry.Poland, "Poland", EInvoiceStatus.Accepted);
        invoice.EInvoice!.Ids.KsefNumber = "5260250274-20270310-0100A0B1C2D3-E4";
        invoice.EInvoice.Ids.QrUrl = "https://qr.ksef.mf.gov.pl/invoice/5260250274/10-03-2027/abc";
        invoice.EInvoice.Receipts.Add(new EInvoiceReceipt { Kind = "UPO", FileName = "UPO.xml", Content = [1, 2, 3] });
        var window = Window();

        window.Open(Company, invoice);

        Assert.True(window.IsOpen);
        Assert.Equal(("KSeF", "Accepted", true), (window.SystemTitle, window.StatusText, window.IsOk));
        Assert.Contains(window.Identifiers, f => f.Label == "KSeF number" && f.Value == invoice.EInvoice.Ids.KsefNumber);
        Assert.True(window.HasQr);
        Assert.StartsWith("QR code I", window.QrCaption);
        Assert.StartsWith("Locked because KSeF accepted it", window.LockLine);
        Assert.Equal([EInvoiceDetailsModalViewModel.DownloadUpo, EInvoiceDetailsModalViewModel.DownloadFile, EInvoiceDetailsModalViewModel.Correct], Keys(window));
        Assert.True(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.Correct).IsPrimary);
        Assert.Contains(window.Totals, t => t.Label == "VAT 23%");
    }

    [Fact]
    public void AGermanInvoice_OffersItsSaveAsEInvoiceWindow()
    {
        var made = Issued(EInvoiceCountry.Germany, "Germany", EInvoiceStatus.Accepted);
        var window = Window();

        window.Open(Company, made);

        Assert.Contains(EInvoiceDetailsModalViewModel.GermanFile, Keys(window));
        Assert.Contains(EInvoiceDetailsModalViewModel.Correct, Keys(window));
    }

    [Fact]
    public async Task TheButtons_DownloadTheFiles_CopyTheNumber_AndOpenTheCorrectiveWindow()
    {
        var invoice = Issued(EInvoiceCountry.Poland, "Poland", EInvoiceStatus.Accepted);
        invoice.EInvoice!.Ids.KsefNumber = "KSEF-42";
        invoice.EInvoice.Receipts.Add(new EInvoiceReceipt { Kind = "UPO", FileName = "UPO.xml", Content = [7] });
        var window = Window();
        window.Open(Company, invoice);

        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.DownloadUpo));
        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.DownloadFile));
        await window.CopyCommand.ExecuteAsync(window.Identifiers.Single(f => f.Label == "KSeF number"));
        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.Correct));

        Assert.Equal(["UPO.xml", invoice.EInvoice.FileName], _saved.Select(s => s.Name));
        Assert.Equal(["KSEF-42"], _copied);
        Assert.Same(invoice, Assert.Single(_corrected));
        Assert.False(window.IsOpen);
    }

    [Fact]
    public void ARejectedInvoice_ShowsWhatWentWrongAndTheDeadline_AndOffersToFixIt()
    {
        var invoice = Issued(EInvoiceCountry.Poland, "Poland", EInvoiceStatus.Rejected);
        invoice.EInvoice!.Deadline = new DateTime(2027, 3, 15, 10, 42, 0, DateTimeKind.Utc);
        invoice.EInvoice.Problems =
        [
            new EInvoiceProblem
            {
                Source = EInvoiceProblemSource.TaxSystem, Code = "450", SystemText = "Błąd weryfikacji semantyki dokumentu",
                Meaning = "The customer's tax number is not valid.", WhatToDo = ["Check the customer's NIP."],
                Field = new EInvoiceFieldRef { Target = EInvoiceFieldTarget.Customer, Name = "TaxNumber" }
            }
        ];
        var window = Window();

        window.Open(Company, invoice);

        Assert.True(window.IsFailed);
        var problem = Assert.Single(window.Problems);
        Assert.Equal(("450", "Błąd weryfikacji semantyki dokumentu", "Check the customer's NIP."), (problem.Code, problem.SystemText, problem.WhatToDo.Single()));
        Assert.StartsWith("Send it again by", window.DeadlineLine);
        Assert.Contains("5 days after the rejection", window.DeadlineLine);
        Assert.Null(window.LockLine);
        Assert.Equal([EInvoiceDetailsModalViewModel.FixTarget, EInvoiceDetailsModalViewModel.FixAndSend], Keys(window));
        Assert.Equal("Edit the customer", window.Actions[0].Text);
        Assert.True(window.Actions[1].IsPrimary);
    }

    [Fact]
    public void AnItalianInvoiceBeingChecked_OffersTheMailboxCheck()
    {
        var invoice = Issued(EInvoiceCountry.Italy, "Italy", EInvoiceStatus.Sending);
        invoice.EInvoice!.Route = EInvoiceRouteKind.Mailbox;
        invoice.EInvoice.Ids.SdiPecAddress = "sdi01@pec.fatturapa.it";
        var window = Window();

        window.Open(Company, invoice);

        Assert.Equal(("SdI", "Sending", true), (window.SystemTitle, window.StatusText, window.IsWaiting));
        Assert.StartsWith("Sent from your PEC mailbox", window.Sentence);
        Assert.Equal("File name", window.Identifiers[0].Label);
        Assert.Contains(window.Identifiers, f => f.Label == "Sent to" && f.Value == "sdi01@pec.fatturapa.it");
        Assert.Equal([EInvoiceDetailsModalViewModel.DownloadFile, EInvoiceDetailsModalViewModel.CheckMailbox, EInvoiceDetailsModalViewModel.Close], Keys(window));
    }

    [Fact]
    public async Task AnExportedItalianFile_IsMarkedSent_ThenTakesSdIsTypedReceipt()
    {
        var invoice = Issued(EInvoiceCountry.Italy, "Italy", EInvoiceStatus.Exported);
        invoice.EInvoice!.Route = EInvoiceRouteKind.FileExport;
        var window = Window();
        window.Open(Company, invoice);
        Assert.Equal([EInvoiceDetailsModalViewModel.DownloadFile, EInvoiceDetailsModalViewModel.AddReceipt, EInvoiceDetailsModalViewModel.MarkSent], Keys(window));

        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.MarkSent));
        Assert.Equal(EInvoiceStatus.Sending, invoice.EInvoice.Status);

        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.AddReceipt));
        Assert.True(window.IsReceiptPanelOpen);
        window.SelectedReceiptOutcome = window.ReceiptOutcomes.Single(o => o.Outcome == Core.EInvoicing.Italian.SdiTypedOutcome.Delivered);
        window.ReceiptSdiId = "12345678";
        window.SaveTypedReceiptCommand.Execute(null);

        Assert.Equal((EInvoiceStatus.Accepted, "12345678"), (invoice.EInvoice.Status, invoice.EInvoice.Ids.SdiIdentifier));
        Assert.False(window.IsReceiptPanelOpen);
        Assert.Contains(window.Identifiers, f => f.Label == "Identificativo SdI");
    }

    [Fact]
    public async Task AnAcceptedHungarianInvoice_CanAskNavForATechnicalAnnulment()
    {
        var invoice = Issued(EInvoiceCountry.Hungary, "Hungary", EInvoiceStatus.Accepted);
        invoice.EInvoice!.Ids.NavTransactionId = "4ULHKYQGXD4OFZ1C";
        var window = Window();
        window.Open(Company, invoice);
        Assert.Contains(EInvoiceDetailsModalViewModel.Annul, Keys(window));

        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.Annul));
        Assert.True(window.IsAnnulPanelOpen);
        window.SelectedAnnulCode = window.AnnulCodes.Single(c => c.Code == "ERRATIC_INVOICE_ISSUE_DATE");
        window.AnnulReason = "Wrong date";
        await window.SendAnnulmentCommand.ExecuteAsync(null);

        Assert.Equal([$"{invoice.InvoiceNumber} ERRATIC_INVOICE_ISSUE_DATE Wrong date"], _annulments);
        Assert.False(window.IsAnnulPanelOpen);
    }

    [Fact]
    public void AFiscalisedCroatianReceipt_ShowsJirAndZki_AndOffersPrintAndRefund()
    {
        Company.Settings.Company.Country = "Croatia";
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Kupac", EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true } });
        var invoice = EInvoicingKit.Invoice(Company);
        invoice.Status = InvoiceStatus.Paid;
        invoice.InvoiceNumber = "214/ZG1/1";
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Croatia,
            Status = EInvoiceStatus.Accepted,
            Ids = new EInvoiceIdentifiers { Jir = "a1b2c3d4-0000-1111-2222-333344445555", Zki = "0123456789abcdef0123456789abcdef" }
        };
        Company.Invoices.Add(invoice);
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { CroatiaPaymentMethod = "K", CroatiaPremises = "ZG1", CroatiaDevice = "1" };
        var window = Window();

        window.Open(Company, invoice);

        Assert.Equal(("Fiscalisation (CIS)", "Fiscalised"), (window.SystemTitle, window.StatusText));
        Assert.StartsWith("Consumer · paid by card", window.Subtitle);
        Assert.Equal(["JIR", "ZKI"], window.Identifiers.Select(f => f.Label));
        Assert.Equal([EInvoiceDetailsModalViewModel.PrintAgain, EInvoiceDetailsModalViewModel.RefundCreditNote], Keys(window));
        Assert.StartsWith("Locked because it was fiscalised", window.LockLine);
    }

    [Fact]
    public void ACountryBuiltElsewhere_ShowsItsIdentifiersGenerically()
    {
        var invoice = Issued(EInvoiceCountry.Greece, "Greece", EInvoiceStatus.Accepted);
        invoice.EInvoice!.Ids.Mark = "400001234567890";
        invoice.EInvoice.Ids.Uid = "ABCDEF";
        var window = Window();

        window.Open(Company, invoice);

        Assert.Contains(window.Identifiers, f => f.Label == "MARK" && f.Value == "400001234567890");
        Assert.Contains(window.Identifiers, f => f.Label == "UID");
    }

    [Fact]
    public async Task AnIssuedCorrectiveDocument_SavesAsAPdf_CarryingItsKsefMarks()
    {
        var invoice = Issued(EInvoiceCountry.Poland, "Poland", EInvoiceStatus.Accepted);
        var note = new CorrectionNote
        {
            Id = "KOR/1", Number = "KOR/1", Kind = DocumentKind.CreditNote, Correction = CorrectionKind.CreditPart, Date = new DateTime(2027, 3, 11),
            InvoiceId = invoice.Id, CustomerId = invoice.CustomerId, Status = CorrectionNoteStatus.Issued,
            EInvoice = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.Accepted,
                Ids = new EInvoiceIdentifiers { KsefNumber = "5252870341-20270311-0A1B2C3D4E5F-11", QrUrl = "https://qr-test.ksef.mf.gov.pl/invoice/x" }
            }
        };
        (Company.CorrectionNotes ??= []).Add(note);
        string? printed = null;
        var window = Window();
        window.PrintPdf = html =>
        {
            printed = html;
            return Task.FromResult<byte[]?>([1, 2, 3]);
        };

        window.Open(Company, note);
        await window.RunCommand.ExecuteAsync(window.Actions.Single(a => a.Key == EInvoiceDetailsModalViewModel.SavePdf));

        Assert.Contains("5252870341-20270311-0A1B2C3D4E5F-11", printed);
        var saved = Assert.Single(_saved);
        Assert.Equal("KOR-1.pdf", saved.Name);
        Assert.Equal([1, 2, 3], saved.Content);
    }
}
