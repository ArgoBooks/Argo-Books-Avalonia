using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

public partial class SupplierModalsViewModel
{
    /// <summary>Whether the company keeps BIR books in the Philippines, which shows the TIN and withholding section.</summary>
    [ObservableProperty]
    private bool _isBirCompany;

    /// <summary>The TIN and expanded withholding tax section a Philippine company sees.</summary>
    public PhilippineSupplierFieldsViewModel Bir { get; } = new();

    private void RefreshBirCompany() => IsBirCompany = BirPack.IsOn(App.CompanyManager?.CompanyData);

    /// <summary>The supplier's withholding as the change history shows it, such as "WC100".</summary>
    private static string BirHistory(SupplierPhilippines? ph) =>
        ph is { Withholds: true } ? ph.Atc ?? string.Empty : string.Empty;
}
