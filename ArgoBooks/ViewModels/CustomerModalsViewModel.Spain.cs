using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services.Spain;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The customer window's IRPF answer for a Spanish professional: whether this customer withholds it from every invoice.</summary>
public partial class CustomerModalsViewModel
{
    [ObservableProperty]
    private bool _showsSpainIrpf;

    [ObservableProperty]
    private bool _modalWithholdsIrpf;

    private void RefreshSpain() =>
        ShowsSpainIrpf = App.CompanyManager?.CompanyData is { } data && SpainRelease.IsOn(data) && SpainCompany.IrpfRate(data, DateTime.Today) != null;

    private CustomerSpain? SpainToSave(CustomerSpain? old) =>
        !ShowsSpainIrpf ? old : ModalWithholdsIrpf ? (old ?? new CustomerSpain()) with { WithholdsIrpf = true } : null;
}
