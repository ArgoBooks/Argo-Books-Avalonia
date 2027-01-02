using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Philippines;

namespace ArgoBooks.ViewModels;

public partial class ExpenseModalsViewModel
{
    public override BirWithholdingCardViewModel BirEwtCard { get; } = new();

    private void OnBirEwtFieldsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Total) or nameof(TaxAmount) or nameof(ModalDate) or nameof(SelectedCounterparty)
            or nameof(IsAddEditModalOpen) or nameof(IsEditMode))
            RefreshBirEwt();
    }

    /// <summary>Works the withholding card out again from the supplier, date and amounts on the form.</summary>
    private void RefreshBirEwt()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || !IsAddEditModalOpen || !BirPack.IsOn(data) || data.GetSupplier(SelectedSupplier?.Id ?? string.Empty) is not { } supplier
            || !BirWithholding.Withholds(supplier))
        {
            BirEwtCard.Working = null;
            return;
        }

        var atc = BirAtcs.Find(supplier.Philippines!.Atc)!;
        BirEwtCard.Working = new BirWithholdingCardWorking(atc, BirWithholding.Work(atc, Total, TaxAmount), Total, (ModalDate ?? DateTimeOffset.Now).DateTime, FormCurrencyCode);
    }

    /// <summary>Records the tax kept back from the supplier as the expense is saved, from the supplier's code at that time.</summary>
    private static void ApplyBirEwt(CompanyData data, Expense expense)
    {
        if (BirPack.IsOn(data))
            expense.BirEwt = BirWithholding.On(data, expense);
    }
}
