using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Services.Czech;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The invoice window's part in Czech invoicing: the files the invoice goes out as.</summary>
public partial class InvoiceModalsViewModel
{
    [ObservableProperty]
    private bool _isCzech;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CzechFileIsdocInside), nameof(CzechFileIsdocSeparate), nameof(CzechFilePdfOnly))]
    private CzechInvoiceFile _czechFile = CzechInvoiceFile.PdfWithIsdoc;

    public bool CzechFileIsdocInside
    {
        get => CzechFile == CzechInvoiceFile.PdfWithIsdoc;
        set { if (value) CzechFile = CzechInvoiceFile.PdfWithIsdoc; }
    }

    public bool CzechFileIsdocSeparate
    {
        get => CzechFile == CzechInvoiceFile.PdfAndIsdoc;
        set { if (value) CzechFile = CzechInvoiceFile.PdfAndIsdoc; }
    }

    public bool CzechFilePdfOnly
    {
        get => CzechFile == CzechInvoiceFile.PdfOnly;
        set { if (value) CzechFile = CzechInvoiceFile.PdfOnly; }
    }

    private void ResetCzech()
    {
        IsCzech = CzechPack.IsOn(App.CompanyManager?.CompanyData);
        CzechFile = CzechInvoiceFile.PdfWithIsdoc;
    }
}
