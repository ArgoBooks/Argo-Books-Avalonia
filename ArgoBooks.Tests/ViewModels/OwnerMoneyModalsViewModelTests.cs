using System.Reflection;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class OwnerMoneyModalsViewModelTests : ModalViewModelTestBase
{
    private static readonly PropertyInfo ConfirmationDialogProperty =
        typeof(App).GetProperty(nameof(App.ConfirmationDialog))!;

    private OwnerMoneyModalsViewModel AddViaForm(string amount, OwnerMoneyDirection direction = OwnerMoneyDirection.In)
    {
        var modals = new OwnerMoneyModalsViewModel();
        modals.OpenAddModal(direction);
        modals.FormAmountText = amount;
        modals.SaveFormCommand.Execute(null);
        return modals;
    }

    [Fact]
    public void SaveNew_MoneyIn_AddsEntryWithNextId()
    {
        var modals = AddViaForm("250");

        var entry = Assert.Single(Company.OwnerMoney);
        Assert.Equal("OWN-00001", entry.Id);
        Assert.Equal(OwnerMoneyDirection.In, entry.Direction);
        Assert.Equal(250m, entry.Amount);
        Assert.Equal(Company.Settings.Localization.Currency, entry.Currency);
        Assert.False(modals.IsFormOpen);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("")]
    public void SaveNew_RejectsZeroOrBlankAmount(string amount)
    {
        var modals = AddViaForm(amount);

        Assert.True(modals.IsFormOpen);
        Assert.NotNull(modals.FormAmountError);
        Assert.Empty(Company.OwnerMoney);
    }

    [Fact]
    public void SaveNew_UndoRemoves_RedoRestores()
    {
        AddViaForm("250");

        Undo();
        Assert.Empty(Company.OwnerMoney);
        Redo();
        Assert.Single(Company.OwnerMoney);
    }

    [Fact]
    public void Edit_ChangingDirection_UndoRestores()
    {
        var entry = new OwnerMoneyEntry { Id = "OWN-00001", Date = DateTime.Today, Direction = OwnerMoneyDirection.In, Amount = 100m, Currency = "USD" };
        Company.OwnerMoney.Add(entry);
        var modals = new OwnerMoneyModalsViewModel();

        modals.OpenEditModal(entry);
        modals.IsMoneyIn = false;
        modals.SaveFormCommand.Execute(null);
        Assert.Equal(OwnerMoneyDirection.Out, entry.Direction);

        Undo();
        Assert.Equal(OwnerMoneyDirection.In, entry.Direction);
        Redo();
        Assert.Equal(OwnerMoneyDirection.Out, entry.Direction);
    }

    [Fact]
    public void Delete_UndoRestores()
    {
        var entry = new OwnerMoneyEntry { Id = "OWN-00001", Date = DateTime.Today, Amount = 100m, Currency = "USD" };
        Company.OwnerMoney.Add(entry);

        var dialog = new ConfirmationDialogViewModel();
        var priorDialog = ConfirmationDialogProperty.GetValue(null);
        var priorContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        ConfirmationDialogProperty.SetValue(null, dialog);
        try
        {
            _ = new OwnerMoneyModalsViewModel().DeleteEntry(entry);
            if (dialog.IsOpen)
                dialog.PrimaryActionCommand.Execute(null);
        }
        finally
        {
            ConfirmationDialogProperty.SetValue(null, priorDialog);
            SynchronizationContext.SetSynchronizationContext(priorContext);
        }

        Assert.Empty(Company.OwnerMoney);
        Undo();
        Assert.Single(Company.OwnerMoney);
    }
}
