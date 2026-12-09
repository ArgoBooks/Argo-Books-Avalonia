using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>
/// Undoing a new invoice takes it back out with what it brought, unless it has been sent, which
/// undo cannot take back.
/// </summary>
public class InvoiceAddUndoTests : ModalViewModelTestBase
{
    private async Task<InvoiceModalsViewModel> SaveDraftAsync(string currency = "USD - US Dollar ($)")
    {
        Company.Customers.Add(new Customer { Id = "CUS-1", Name = "Acme" });
        var vm = new InvoiceModalsViewModel();
        vm.OpenCreateModal();
        vm.SelectedCustomer = vm.CustomerOptions.First(c => c.Id == "CUS-1");
        vm.SelectedCurrency = vm.AvailableCurrencies.First(c => c.StartsWith(currency[..3], StringComparison.Ordinal));
        vm.ModalIssueDate = new DateTimeOffset(new DateTime(2026, 3, 1), TimeSpan.Zero);
        vm.ModalDueDate = new DateTimeOffset(new DateTime(2026, 4, 1), TimeSpan.Zero);
        await vm.SaveAsDraftCommand.ExecuteAsync(null);
        return vm;
    }

    [Fact]
    public async Task UndoingAnInvoiceSentSinceItWasAdded_LeavesItAndDropsTheStep()
    {
        await SaveDraftAsync();
        Assert.Single(Company.Invoices).Status = InvoiceStatus.Sent;

        Assert.False(App.UndoRedoManager.Undo());

        Assert.Single(Company.Invoices);
        Assert.False(App.UndoRedoManager.CanRedo);
    }

    [Fact]
    public async Task UndoAndRedo_TakeTheInvoicesWaitingConversionOutAndBack()
    {
        UseNoExchangeRates();
        await SaveDraftAsync("EUR");
        var queued = Assert.Single(Company.PendingConversions);

        Undo();
        Assert.Empty(Company.PendingConversions);

        Redo();
        Assert.Same(queued, Assert.Single(Company.PendingConversions));
    }
}
