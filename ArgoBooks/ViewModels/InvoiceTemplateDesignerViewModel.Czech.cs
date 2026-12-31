using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Czech;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The options only a Czech company's invoices print: the Czech wording and the QR Platba code.</summary>
public partial class InvoiceTemplateDesignerViewModel
{
    public bool IsCzech => CzechPack.IsOn(App.CompanyManager?.CompanyData);

    [ObservableProperty]
    private bool _showQrPlatba = true;

    [ObservableProperty]
    private bool _printInCzech = true;

    partial void OnShowQrPlatbaChanged(bool oldValue, bool newValue)
    {
        RecordChange("Toggle QR Platba code", v => ShowQrPlatba = v, oldValue, newValue);
        UpdatePreview();
    }

    partial void OnPrintInCzechChanged(bool oldValue, bool newValue)
    {
        RecordChange("Toggle printing in Czech", v => PrintInCzech = v, oldValue, newValue);
        UpdatePreview();
    }

    private string? CzechPreview(InvoiceTemplate template, CompanyData companyData) =>
        _emailService.RenderCzechTemplatePreview(template, companyData);

    private void CopyCzechOptionsTo(InvoiceTemplate template)
    {
        template.ShowQrPlatba = ShowQrPlatba;
        template.PrintInCzech = PrintInCzech;
    }

    private void LoadCzechOptions(InvoiceTemplate template)
    {
        OnPropertyChanged(nameof(IsCzech));
        ShowQrPlatba = template.ShowQrPlatba;
        PrintInCzech = template.PrintInCzech;
    }

    private static void RestoreCzechOptions(InvoiceTemplate target, InvoiceTemplate snapshot)
    {
        target.ShowQrPlatba = snapshot.ShowQrPlatba;
        target.PrintInCzech = snapshot.PrintInCzech;
    }
}
