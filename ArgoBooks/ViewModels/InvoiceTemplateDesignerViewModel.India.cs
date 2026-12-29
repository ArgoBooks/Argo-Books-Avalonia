using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A copy label choice, named for the designer's dropdown.</summary>
public sealed record CopyLabelOption(IndiaCopyLabel Value, string Name)
{
    public override string ToString() => Name;
}

/// <summary>The options only an Indian company's invoices print: copy labels, rounding, the UPI QR and the signature.</summary>
public partial class InvoiceTemplateDesignerViewModel
{
    public event EventHandler? BrowseSignatureRequested;

    public bool IsIndia => IndiaCompany.Is(App.CompanyManager?.CompanyData);

    public IReadOnlyList<CopyLabelOption> CopyLabelOptions { get; } =
    [
        new(IndiaCopyLabel.OriginalForRecipient, "Original for Recipient".Translate()),
        new(IndiaCopyLabel.None, "None".Translate()),
        new(IndiaCopyLabel.ThreeCopies, "Three copies".Translate())
    ];

    [ObservableProperty]
    private IndiaCopyLabel _copyLabel = IndiaCopyLabel.OriginalForRecipient;

    public CopyLabelOption SelectedCopyLabel
    {
        get => CopyLabelOptions.First(o => o.Value == CopyLabel);
        set
        {
            if (value != null)
                CopyLabel = value.Value;
        }
    }

    [ObservableProperty]
    private bool _roundToWholeRupees = true;

    [ObservableProperty]
    private bool _showUpiQr = true;

    [ObservableProperty]
    private string? _signatureBase64;

    public bool HasSignature => !string.IsNullOrEmpty(SignatureBase64);

    partial void OnCopyLabelChanged(IndiaCopyLabel oldValue, IndiaCopyLabel newValue)
    {
        RecordChange("Change copy label", v => CopyLabel = v, oldValue, newValue);
        OnPropertyChanged(nameof(SelectedCopyLabel));
        UpdatePreview();
    }

    partial void OnRoundToWholeRupeesChanged(bool oldValue, bool newValue)
    {
        RecordChange("Toggle rounding to whole rupees", v => RoundToWholeRupees = v, oldValue, newValue);
        UpdatePreview();
    }

    partial void OnShowUpiQrChanged(bool oldValue, bool newValue)
    {
        RecordChange("Toggle UPI QR code", v => ShowUpiQr = v, oldValue, newValue);
        UpdatePreview();
    }

    partial void OnSignatureBase64Changed(string? oldValue, string? newValue)
    {
        RecordChange("Change signature", v => SignatureBase64 = v, oldValue, newValue);
        OnPropertyChanged(nameof(HasSignature));
        UpdatePreview();
    }

    [RelayCommand]
    private void SelectSignature() => BrowseSignatureRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Sets the signature image from a picture file.</summary>
    public void SetSignatureFromFile(string filePath)
    {
        try
        {
            SignatureBase64 = Convert.ToBase64String(SharedFileReader.ReadAllBytes(filePath));
        }
        catch (Exception ex)
        {
            UserFileFailure.Report(App.ErrorLogger, ex, "Failed to load signature", Core.Models.Telemetry.ErrorCategory.FileSystem, "SignatureFileUnreadable");
        }
    }

    [RelayCommand]
    private void RemoveSignature() => SignatureBase64 = null;

    private void CopyIndiaOptionsTo(InvoiceTemplate template)
    {
        template.CopyLabel = CopyLabel;
        template.RoundToWholeRupees = RoundToWholeRupees;
        template.ShowUpiQr = ShowUpiQr;
        template.SignatureBase64 = SignatureBase64;
    }

    private void LoadIndiaOptions(InvoiceTemplate template)
    {
        OnPropertyChanged(nameof(IsIndia));
        CopyLabel = template.CopyLabel;
        RoundToWholeRupees = template.RoundToWholeRupees;
        ShowUpiQr = template.ShowUpiQr;
        SignatureBase64 = template.SignatureBase64;
    }

    private static void RestoreIndiaOptions(InvoiceTemplate target, InvoiceTemplate snapshot)
    {
        target.CopyLabel = snapshot.CopyLabel;
        target.RoundToWholeRupees = snapshot.RoundToWholeRupees;
        target.ShowUpiQr = snapshot.ShowUpiQr;
        target.SignatureBase64 = snapshot.SignatureBase64;
    }
}
