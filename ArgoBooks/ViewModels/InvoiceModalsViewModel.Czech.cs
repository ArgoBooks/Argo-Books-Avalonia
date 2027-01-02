using System.ComponentModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Czech;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Services;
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

    /// <summary>Whether this Czech invoice goes by email with its files, so sending needs no payment portal.</summary>
    public bool CzechSendsByEmail => IsCzech && CzechInvoiceFiles.SendsByEmail(App.CompanyManager?.CompanyData, HasPremium);

    /// <summary>Whether the invoice can be sent: through the payment portal, or by email for a Czech company with a bank account.</summary>
    public bool CanSend => IsPortalReady || CzechSendsByEmail;

    partial void OnIsCzechChanged(bool value) => OnPropertyChanged(nameof(CanSend));

    partial void OnIsPortalReadyChanged(bool value) => OnPropertyChanged(nameof(CanSend));

    partial void OnHasPremiumChanged(bool value) => OnPropertyChanged(nameof(CanSend));

    private void ResetCzech()
    {
        IsCzech = CzechPack.IsOn(App.CompanyManager?.CompanyData);
        CzechFile = CzechInvoiceFile.PdfWithIsdoc;
    }

    // Each customer keeps the files their invoices last went out as, so choosing the customer brings the choice back.
    private void OnCzechPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SelectedCustomer) && IsCzech && SelectedCustomer?.Id is { } id)
            CzechFile = IsdocPdf.ChoiceFor(App.CompanyManager?.CompanyData?.GetCustomer(id));
    }

    /// <summary>Keeps the chosen files for the customer's next invoice.</summary>
    public void RememberCzechFile()
    {
        if (IsCzech && !IsViewOnly && App.CompanyManager?.CompanyData is { } data)
            IsdocPdf.Remember(data, SelectedCustomer?.Id, CzechFile);
    }

    /// <summary>The invoice the Download button saves and the files it goes as, or null when the company is not Czech.</summary>
    public (Invoice Invoice, CzechInvoiceFile Choice)? CzechDownload()
    {
        if (!IsCzech || App.CompanyManager?.CompanyData is not { } data)
            return null;
        if (!IsViewOnly)
            return (FormInvoice(), CzechFile);
        return data.GetInvoice(_viewingInvoiceId) is { } invoice ? (invoice, IsdocPdf.ChoiceFor(data.GetCustomer(invoice.CustomerId))) : null;
    }

    // Returns why the email failed, or null once it has gone with the chosen files.
    private async Task<(string? Failure, bool MayHaveSent)> EmailCzechAsync(CompanyData data, Invoice invoice, Core.Models.Invoices.InvoiceTemplate template)
    {
        var result = await CzechInvoiceFiles.EmailAsync(data, invoice, template, CzechFile);
        if (result.Failure == null)
            RememberCzechFile();
        return result;
    }
}
