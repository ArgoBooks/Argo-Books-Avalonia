using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.India;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Invoices tab: the wording of the message an invoice is shared with on WhatsApp.</summary>
public partial class SettingsModalViewModel
{
    private string _originalWhatsAppMessage = string.Empty;

    /// <summary>Shown only for a company that shares invoices on WhatsApp, the tab's one setting.</summary>
    [ObservableProperty]
    private bool _isInvoicesTabVisible;

    [ObservableProperty]
    private string _whatsAppMessage = string.Empty;

    /// <summary>The placeholders the message can use, as the tab lists them.</summary>
    public string WhatsAppPlaceholders => string.Join("  ", WhatsAppShare.Placeholders);

    private bool InvoiceSettingsChanged => WhatsAppMessage != _originalWhatsAppMessage;

    internal void LoadInvoiceSettings(CompanyData? data)
    {
        IsInvoicesTabVisible = ShareOnWhatsAppViewModel.Offers(data);
        WhatsAppMessage = string.IsNullOrWhiteSpace(data?.Settings.WhatsAppMessage)
            ? WhatsAppShare.DefaultMessage
            : data.Settings.WhatsAppMessage;
        _originalWhatsAppMessage = WhatsAppMessage;
    }

    // Argo Books' own wording is kept as no setting, so a later change to it reaches companies that never edited theirs.
    internal void SaveInvoiceSettings(CompanySettings settings)
    {
        var text = WhatsAppMessage.Replace("\r\n", "\n").Trim();
        settings.WhatsAppMessage = text.Length == 0 || text == WhatsAppShare.DefaultMessage ? null : text;
        if (text.Length == 0)
            WhatsAppMessage = WhatsAppShare.DefaultMessage;
        _originalWhatsAppMessage = WhatsAppMessage;
    }

    private void RevertInvoiceSettings() => WhatsAppMessage = _originalWhatsAppMessage;
}
