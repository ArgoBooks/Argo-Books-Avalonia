using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Invoices page of a French business: the button to its e-reporting.</summary>
public partial class InvoicesPageViewModel
{
    [ObservableProperty]
    private bool _showsFrenchEReporting;

    private void LoadFrance(CompanyData? data) =>
        ShowsFrenchEReporting = EInvoiceCountries.For(data) == EInvoiceCountry.France && data?.Settings.EInvoicing?.France is { Enabled: true };

    [RelayCommand]
    private void OpenFrenchEReporting() => App.FrenchEReportingModalViewModel?.Open();
}
