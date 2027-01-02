using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Services.Philippines;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

public partial class SupplierModalsViewModel
{
    /// <summary>Whether the company keeps BIR books in the Philippines, which shows the TIN and withholding section.</summary>
    [ObservableProperty]
    private bool _isBirCompany;

    /// <summary>Whether the company is registered for GST in Singapore, which shows the Singapore Customs choice.</summary>
    [ObservableProperty]
    private bool _isSingaporeGstCompany;

    /// <summary>Whether the supplier is Singapore Customs, whose import permits already carry the import GST to IRAS.</summary>
    [ObservableProperty]
    private bool _modalIsSingaporeCustoms;

    /// <summary>The TIN and expanded withholding tax section a Philippine company sees.</summary>
    public PhilippineSupplierFieldsViewModel Bir { get; } = new();

    private void RefreshBirCompany() => IsBirCompany = BirPack.IsOn(App.CompanyManager?.CompanyData);

    partial void OnModalCountryChanged(string value) => Bir.IsPhilippineSupplier = PhilippineSupplierFieldsViewModel.IsInPhilippines(value);

    /// <summary>The supplier's withholding as the change history shows it, such as "WC100".</summary>
    private static string BirHistory(SupplierPhilippines? ph) =>
        ph is { Withholds: true } ? ph.Atc ?? string.Empty : string.Empty;
}
