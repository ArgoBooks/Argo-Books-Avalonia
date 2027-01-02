using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Services;
using ArgoBooks.Tests.Services.Philippines;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Voiding a posted invoice or expense of a BIR company, and the customer's tax code, as one undo step each with the app's other actions.</summary>
public class BirVoidModalsTests : ModalViewModelTestBase
{
    private const string WrongClient = "Typed for the wrong client. Reissued to Pasig River Foods, Inc. as SI-000147.";
    private const string Estimate = "Keyed from the meter estimate. Entered again from the bill.";

    private Invoice SeedInvoice()
    {
        BirVoidsStudio.Setup(Company);
        var invoice = BirVoidsStudio.Invoice(Company, "SI-000146", "CUS-003", new DateTime(2026, 12, 21), 92000m);
        Company.Revenues.Add(new Revenue { Id = "REV-SI-000146", InvoiceId = invoice.Id, Amount = 92000m, Total = 103040m, Date = invoice.IssueDate });
        return invoice;
    }

    private Expense SeedBill()
    {
        BirVoidsStudio.Setup(Company);
        return BirVoidsStudio.Purchase(Company, "EXP-PH-POWER-202612", "MPD-202612", new DateTime(2026, 12, 14), 19050m);
    }

    [Fact]
    public void VoidingAnInvoice_KeepsItCancelledWithTheReason_InOneStep()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var invoice = SeedInvoice();

        new InvoiceModalsViewModel().VoidInvoice(invoice, WrongClient, "Maria Santos");

        Assert.Equal(InvoiceStatus.Cancelled, Assert.Single(Company.Invoices).Status);
        Assert.Empty(Company.Revenues);
        var entry = Assert.Single(Company.Settings.Company.Philippines!.Voids);
        Assert.Equal((BirVoidKind.Invoice, "SI-000146", WrongClient, "Maria Santos", 103040m), (entry.Kind, entry.Number, entry.Reason, entry.VoidedBy, entry.Amount));
        Assert.Equal(1, App.UndoRedoManager.UndoCount);
        Assert.Equal("Void invoice 'SI-000146'", App.UndoRedoManager.UndoDescription);
    }

    [Fact]
    public void UndoingAnInvoiceVoid_PutsTheSaleBack_AndRedoVoidsItAgain()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var invoice = SeedInvoice();
        new InvoiceModalsViewModel().VoidInvoice(invoice, WrongClient, "Maria Santos");

        Undo();
        Assert.Equal(InvoiceStatus.Sent, invoice.Status);
        Assert.Single(Company.Revenues);
        Assert.Empty(Company.Settings.Company.Philippines!.Voids);

        Redo();
        Assert.Equal(InvoiceStatus.Cancelled, invoice.Status);
        Assert.Empty(Company.Revenues);
        Assert.Single(Company.Settings.Company.Philippines!.Voids);
    }

    [Fact]
    public async Task VoidingAnExpense_KeepsItWholeInTheVoid_InOneStep()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var bill = SeedBill();

        await new ExpenseModalsViewModel().VoidExpenseAsync(bill, Estimate, "Maria Santos", enterAgain: false);

        Assert.Empty(Company.Expenses);
        var entry = Assert.Single(Company.Settings.Company.Philippines!.Voids);
        Assert.Same(bill, entry.Purchase);
        Assert.Equal((BirVoidKind.Purchase, "MPD-202612", "Makati Power Distribution Co.", 21336m), (entry.Kind, entry.Number, entry.Party, entry.Amount));
        Assert.Equal("Void expense 'MPD-202612'", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Same(bill, Assert.Single(Company.Expenses));
        Assert.Empty(Company.Settings.Company.Philippines!.Voids);

        Redo();
        Assert.Empty(Company.Expenses);
        Assert.Single(Company.Settings.Company.Philippines!.Voids);
    }

    [Fact]
    public async Task VoidAndEnterAgain_OpensTheCopyOnTheBillsDate()
    {
        using var _ = new BirVoidsReleaseScope(true);
        var bill = SeedBill();
        var expenses = new ExpenseModalsViewModel();

        await expenses.VoidExpenseAsync(bill, Estimate, "Maria Santos", enterAgain: true);

        Assert.Empty(Company.Expenses);
        Assert.True(expenses.IsAddEditModalOpen);
        Assert.Equal("Enter MPD-202612 again", expenses.ModalTitle);
        Assert.Equal(new DateTime(2026, 12, 14), expenses.ModalDate?.Date);
    }

    [Fact]
    public void AVoid_IsAuditedAsVoided_WithItsReason()
    {
        var log = new EventLogService { VoidsAreDeletions = () => true };
        log.SetPendingNote(WrongClient);

        var evt = log.RecordFromAction(new DelegateAction("Void invoice 'SI-000146'", () => { }, () => { }));

        Assert.Equal(AuditAction.Deleted, evt.Action);
        Assert.Equal("Invoice", evt.EntityType);
        Assert.Equal("SI-000146", evt.EntityName);
        Assert.Equal(WrongClient, evt.Note);
    }

    [Fact]
    public async Task PickingTheTaxCode_FillsItsRate_AndSavingIsOneUndoableStep()
    {
        using var _ = new BirVoidsReleaseScope(true);
        BirVoidsStudio.Setup(Company);
        Company.Settings.Company.Philippines!.WithholdingCustomers.Single(w => w.CustomerId == "CUS-001").Atc = null;
        var customers = new CustomerModalsViewModel();
        customers.OpenEditModal(new CustomerDisplayItem { Id = "CUS-001" });
        Assert.True(customers.IsBirCompany);
        Assert.All(customers.AtcOptions, a => Assert.StartsWith("WC", a.Code));

        customers.ModalWithholdingPercent = "1";
        customers.ModalWithholdingAtc = BirAtcs.Find("WC160");
        Assert.Equal("2", customers.ModalWithholdingPercent);
        await customers.SaveEditedCustomerAsync();

        var withholding = Company.Settings.Company.Philippines.WithholdingCustomers.Single(w => w.CustomerId == "CUS-001");
        Assert.Equal(("WC160", 2m), (withholding.Atc, withholding.Percent));
        Assert.Equal(1, App.UndoRedoManager.UndoCount);
        Assert.Equal("Edit customer 'Bantayan Land Corporation'", App.UndoRedoManager.UndoDescription);

        Undo();
        Assert.Null(Company.Settings.Company.Philippines.WithholdingCustomers.Single(w => w.CustomerId == "CUS-001").Atc);
    }

    [Fact]
    public void WithTheSwitchOff_TheCustomerWindowHasNoTaxCode()
    {
        using var _ = new BirVoidsReleaseScope(false);
        BirVoidsStudio.Setup(Company);
        var customers = new CustomerModalsViewModel();

        customers.OpenEditModal(new CustomerDisplayItem { Id = "CUS-001" });

        Assert.False(customers.IsBirCompany);
    }
}
