using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class ExpensesPageViewModel
{
    /// <summary>True for a company whose e-invoicing country is on, which receives its supplier invoices here.</summary>
    public bool ShowIncomingInvoices => IncomingEInvoices.Shows(App.CompanyManager?.CompanyData);

    public string IncomingInvoicesText
    {
        get
        {
            var waiting = App.CompanyManager?.CompanyData?.IncomingEInvoices?.Count(i => i.Status == IncomingEInvoiceStatus.New) ?? 0;
            return waiting > 0 ? "Incoming invoices ({0})".TranslateFormat(waiting) : "Incoming invoices".Translate();
        }
    }

    [RelayCommand]
    private void OpenIncomingInvoices() => App.IncomingEInvoicesModalViewModel?.Open(LoadExpenses);

    private void RefreshIncomingButton()
    {
        OnPropertyChanged(nameof(ShowIncomingInvoices));
        OnPropertyChanged(nameof(IncomingInvoicesText));
    }
}
