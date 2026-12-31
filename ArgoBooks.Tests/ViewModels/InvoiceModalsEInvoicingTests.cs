using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// The invoice window with e-invoicing: an invoice the tax system holds opens the corrective window
/// instead of being edited, deleted or cancelled, a rejected one is fixed and goes again, and a
/// Canadian or US company's invoices work exactly as before.
/// </summary>
public sealed class InvoiceModalsEInvoicingTests : ModalViewModelTestBase, IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly List<Invoice> _corrected = [];
    private readonly Action<Invoice>? _priorCorrection = App.OpenEInvoiceCorrection;

    public InvoiceModalsEInvoicingTests()
    {
        App.OpenEInvoiceCorrection = _corrected.Add;
    }

    public new void Dispose()
    {
        App.OpenEInvoiceCorrection = _priorCorrection;
        _scope.Dispose();
        base.Dispose();
    }

    private Invoice IssuedInPoland(EInvoiceStatus status)
    {
        _scope.Use(EInvoiceCountry.Poland);
        Company.Settings.Company.Country = "Poland";
        var settings = (Company.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Poland);
        settings.Enabled = true;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Kowalski Sp. z o.o.", Email = "faktury@kowalski.test" });

        var invoice = EInvoicingKit.Invoice(Company);
        EInvoicingKit.Issue(Company, invoice);
        Company.Revenues.Add(new Revenue { Id = "REV-1", Amount = invoice.Total, InvoiceId = invoice.Id });
        invoice.EInvoice!.Status = status;
        if (status != EInvoiceStatus.WaitingToSend)
            Company.EInvoiceOutbox!.Clear();
        return invoice;
    }

    [Fact]
    public void ALockedInvoice_OpensTheCorrectiveWindow_InsteadOfTheEditor()
    {
        var invoice = IssuedInPoland(EInvoiceStatus.Accepted);
        var vm = new InvoiceModalsViewModel();

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = invoice.Id });

        Assert.Same(invoice, Assert.Single(_corrected));
        Assert.False(vm.IsCreateEditModalOpen);
    }

    [Fact]
    public void DeletingALockedInvoice_OpensTheCorrectiveWindow_AndKeepsIt()
    {
        var invoice = IssuedInPoland(EInvoiceStatus.Accepted);

        new InvoiceModalsViewModel().OpenDeleteConfirm(new InvoiceDisplayItem { Id = invoice.Id });

        Assert.Same(invoice, Assert.Single(_corrected));
        Assert.Equal((InvoiceStatus.Sent, 1), (invoice.Status, Company.Invoices.Count));
    }

    [Fact]
    public void CancellingAnInvoiceStillWaitingToSend_TakesItOutOfTheOutbox_AndUndoPutsItBack()
    {
        var invoice = IssuedInPoland(EInvoiceStatus.WaitingToSend);
        var vm = new InvoiceModalsViewModel();

        vm.CancelInvoice(invoice);

        Assert.Equal((InvoiceStatus.Cancelled, EInvoiceStatus.NotNeeded, "FV/2027/0001"), (invoice.Status, invoice.EInvoice!.Status, invoice.InvoiceNumber));
        Assert.Empty(Company.EInvoiceOutbox!);

        Undo();

        Assert.Equal((InvoiceStatus.Sent, EInvoiceStatus.WaitingToSend), (invoice.Status, invoice.EInvoice.Status));
        Assert.Single(Company.EInvoiceOutbox!);

        Redo();

        Assert.Equal(EInvoiceStatus.NotNeeded, invoice.EInvoice.Status);
        Assert.Empty(Company.EInvoiceOutbox!);
    }

    [Fact]
    public async Task ARejectedInvoice_ReopensAndGoesAgainWhenSaved_UnderItsNumberAndDate()
    {
        var invoice = IssuedInPoland(EInvoiceStatus.Rejected);
        invoice.EInvoice!.Problems = [EInvoicingKit.Problem("KSeF 450")];
        var vm = new InvoiceModalsViewModel();

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = invoice.Id });
        Assert.True(vm.IsCreateEditModalOpen);
        Assert.Empty(_corrected);

        vm.ModalIssueDate = new DateTimeOffset(EInvoicingKit.IssueDay.AddDays(5));
        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal(("FV/2027/0001", EInvoicingKit.IssueDay), (invoice.InvoiceNumber, invoice.IssueDate));
        Assert.Equal(EInvoiceStatus.WaitingToSend, invoice.EInvoice.Status);
        Assert.Contains(invoice.EInvoice.History, h => h.Text == EInvoiceResults.SentAgain);
        Assert.Single(Company.EInvoiceOutbox!);
        Assert.Equal(invoice.Id, Assert.Single(Company.Revenues).InvoiceId);
    }

    [Fact]
    public void TheRefundButton_OnALockedInvoice_NeedsACreditNoteFirst()
    {
        var invoice = IssuedInPoland(EInvoiceStatus.Accepted);

        Assert.True(EInvoiceLock.RefundNeedsCreditNote(Company, invoice));
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void ElsewhereADraft_StillOpensForEditing(string country)
    {
        var invoice = Plain(country, InvoiceStatus.Draft);
        var vm = new InvoiceModalsViewModel();

        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = invoice.Id });

        Assert.True(vm.IsCreateEditModalOpen);
        Assert.Empty(_corrected);
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void ElsewhereASentInvoice_StillDeletes_WithUndo(string country)
    {
        var invoice = Plain(country, InvoiceStatus.Sent);
        Assert.False(EInvoiceLock.IsLocked(invoice));
        Assert.False(DocumentNumbering.CancelsInsteadOfDeleting(invoice));

        new InvoiceModalsViewModel().DeleteInvoice(invoice);
        Assert.Empty(Company.Invoices);

        Undo();

        Assert.Same(invoice, Assert.Single(Company.Invoices));
        Assert.Empty(_corrected);
    }

    [Theory]
    [InlineData("Canada")]
    [InlineData("United States")]
    public void ElsewhereNoRecordOrOutboxItemIsMade_AndNumbersAreUnchanged(string country)
    {
        _scope.Use(EInvoiceCountry.Poland);
        _scope.Use(EInvoiceCountry.Germany);
        var invoice = Plain(country, InvoiceStatus.Draft);

        Assert.Null(EInvoiceIssuer.Begin(Company, invoice));
        Assert.Null(EInvoiceIssuer.PeekNumber(Company, invoice, invoice.IssueDate));
        Assert.Null(DocumentNumbering.ForEInvoicing(Company));
        Assert.False(EInvoiceLock.RefundNeedsCreditNote(Company, invoice));
        Assert.Equal(IdGenerator.FormatInvoiceNumber(1), invoice.InvoiceNumber);
        Assert.Null(invoice.EInvoice);
        Assert.Null(Company.EInvoiceOutbox);
        Assert.Null(Company.CorrectionNotes);
    }

    private Invoice Plain(string country, InvoiceStatus status)
    {
        Company.Settings.Company.Country = country;
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Maple Leaf Supplies" });
        var invoice = new Invoice
        {
            Id = new IdGenerator(Company).NextInvoiceId(issueDate: new DateTime(2027, 3, 10)),
            InvoiceNumber = new IdGenerator(Company).NextInvoiceNumber(),
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2027, 3, 10),
            DueDate = new DateTime(2027, 4, 9),
            Status = status,
            Total = 100m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100m } }
        };
        Company.Invoices.Add(invoice);
        return invoice;
    }
}
