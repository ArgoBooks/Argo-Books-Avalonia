using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Regression tests for editing/saving existing draft invoices.
/// </summary>
[Collection("ModalViewModels")]
public class InvoiceDraftEditTests : ModalViewModelTestBase
{
    // "Continue" an existing draft, then click "Save as draft". This should update the same invoice,
    // not create a second one.
    [Fact]
    public async Task SaveAsDraft_WhenContinuingAnExistingDraft_DoesNotCreateADuplicate()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        Company.Invoices.Add(new Invoice
        {
            Id = "INV-1",
            InvoiceNumber = "INV-1",
            CustomerId = "CUS-1",
            Status = InvoiceStatus.Draft,
            Total = 100.00m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100.00m } }
        });

        var vm = new InvoiceModalsViewModel();
        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Single(Company.Invoices);
    }

    // The options beside the invoice are saved with it, so changing one is unsaved work. An
    // untouched draft must not count as changed, or closing it would ask for no reason.
    [Fact]
    public void ChangingOnlyAnOption_WhenContinuingADraft_CountsAsAChange()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        Company.Invoices.Add(new Invoice
        {
            Id = "INV-1",
            InvoiceNumber = "INV-1",
            CustomerId = "CUS-1",
            Status = InvoiceStatus.Draft,
            Total = 100.00m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100.00m } }
        });

        var vm = new InvoiceModalsViewModel();
        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        Assert.False(vm.HasEditModalChanges);

        vm.OptPassProcessingFee = !vm.OptPassProcessingFee;

        Assert.True(vm.HasEditModalChanges);
    }

    [Fact]
    public async Task SaveAsDraft_WhenContinuingADraft_CanBeUndoneAndRedone()
    {
        var vm = ContinueDraft();
        vm.ModalNotes = "Thanks for your business";
        vm.LineItems[0].UnitPrice = 150m;

        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var invoice = Assert.Single(Company.Invoices);
        Assert.Equal(("Thanks for your business", 150m), (invoice.Notes, invoice.LineItems[0].UnitPrice));

        Undo();
        Assert.Equal((string.Empty, 100m, 100m), (invoice.Notes, invoice.LineItems[0].UnitPrice, invoice.Total));

        Redo();
        Assert.Equal(("Thanks for your business", 150m, 150m), (invoice.Notes, invoice.LineItems[0].UnitPrice, invoice.Total));
    }

    [Fact]
    public async Task UndoingADraftEdit_AfterTheInvoiceWasSent_LeavesWhatTheCustomerGot()
    {
        var vm = ContinueDraft();
        vm.ModalNotes = "Thanks for your business";
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var invoice = Assert.Single(Company.Invoices);
        invoice.Status = InvoiceStatus.Sent;

        Assert.False(App.UndoRedoManager.Undo());

        Assert.Equal("Thanks for your business", invoice.Notes);
    }

    /// <summary>The schedule set up from a draft copies the draft as it is finished, and undo puts the schedule back too.</summary>
    [Fact]
    public async Task SaveAsDraft_TheDraftAScheduleWasSetUpFrom_UpdatesTheSchedule()
    {
        var vm = ContinueDraft();
        var schedule = LinkSchedule(sourceInvoiceId: "INV-1");
        vm.LineItems[0].UnitPrice = 150m;

        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        var saved = (schedule.Amount, schedule.Template!.Total);
        Undo();
        var undone = (schedule.Amount, schedule.Template!.Total);
        Redo();

        Assert.Equal((150m, 150m), saved);
        Assert.Equal((100m, 100m), undone);
        Assert.Equal((150m, 150m), (schedule.Amount, schedule.Template!.Total));
    }

    /// <summary>A draft the schedule generated is not its source, so editing it leaves the schedule as it was.</summary>
    [Fact]
    public async Task SaveAsDraft_AnInvoiceTheScheduleGenerated_LeavesTheScheduleAlone()
    {
        var vm = ContinueDraft();
        var schedule = LinkSchedule(sourceInvoiceId: "INV-0");
        vm.LineItems[0].UnitPrice = 150m;

        await vm.SaveAsDraftCommand.ExecuteAsync(null);

        Assert.Equal((100m, 100m), (schedule.Amount, schedule.Template!.Total));
    }

    private RecurringInvoice LinkSchedule(string sourceInvoiceId)
    {
        var invoice = Company.Invoices.Single();
        var schedule = new RecurringInvoice
        {
            Id = "REC-INV-001",
            CustomerId = "CUS-1",
            Amount = 100m,
            Description = "Widget",
            Frequency = Frequency.Monthly,
            StartDate = DateTime.Today.AddMonths(1),
            NextInvoiceDate = DateTime.Today.AddMonths(1),
            Status = RecurringInvoiceStatus.Active,
            SourceInvoiceId = sourceInvoiceId,
            Template = RecurringInvoiceService.BuildTemplateFrom(invoice)
        };
        invoice.RecurringInvoiceId = schedule.Id;
        Company.RecurringInvoices.Add(schedule);
        return schedule;
    }

    private InvoiceModalsViewModel ContinueDraft()
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        Company.Invoices.Add(new Invoice
        {
            Id = "INV-1",
            InvoiceNumber = "INV-1",
            CustomerId = "CUS-1",
            Status = InvoiceStatus.Draft,
            Subtotal = 100.00m,
            Total = 100.00m,
            TotalUSD = 100.00m,
            Balance = 100.00m,
            LineItems = { new LineItem { Description = "Widget", Quantity = 1, UnitPrice = 100.00m } }
        });

        var vm = new InvoiceModalsViewModel();
        vm.ContinueDraftInvoice(new InvoiceDisplayItem { Id = "INV-1" });
        return vm;
    }
}
