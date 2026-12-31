using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Czech;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The option only a Czech company's invoices print: the QR Platba code.</summary>
public partial class InvoiceTemplateDesignerViewModel
{
    public bool IsCzech => CzechPack.IsOn(App.CompanyManager?.CompanyData);

    [ObservableProperty]
    private bool _showQrPlatba = true;

    partial void OnShowQrPlatbaChanged(bool oldValue, bool newValue)
    {
        RecordChange("Toggle QR Platba code", v => ShowQrPlatba = v, oldValue, newValue);
        UpdatePreview();
    }

    private void CopyCzechOptionsTo(InvoiceTemplate template) => template.ShowQrPlatba = ShowQrPlatba;

    private void LoadCzechOptions(InvoiceTemplate template)
    {
        OnPropertyChanged(nameof(IsCzech));
        ShowQrPlatba = template.ShowQrPlatba;
    }

    private static void RestoreCzechOptions(InvoiceTemplate target, InvoiceTemplate snapshot) => target.ShowQrPlatba = snapshot.ShowQrPlatba;
}
